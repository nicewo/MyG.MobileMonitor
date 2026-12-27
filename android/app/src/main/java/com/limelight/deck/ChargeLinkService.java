package com.limelight.deck;

import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.app.Service;
import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.SharedPreferences;
import android.content.pm.ServiceInfo;
import android.net.ConnectivityManager;
import android.net.Network;
import android.net.NetworkCapabilities;
import android.net.NetworkRequest;
import android.os.BatteryManager;
import android.os.Build;
import android.os.Handler;
import android.os.IBinder;
import android.os.Looper;
import android.os.PowerManager;

import androidx.annotation.NonNull;
import androidx.core.app.NotificationCompat;
import androidx.core.app.ServiceCompat;
import androidx.core.content.ContextCompat;
import androidx.preference.PreferenceManager;

import com.limelight.BuildConfig;
import com.limelight.LimeLog;
import com.limelight.R;
import com.limelight.binding.crypto.AndroidCryptoProvider;
import com.limelight.computers.ComputerManagerService;
import com.limelight.nvstream.http.ComputerDetails;
import com.limelight.nvstream.mdns.JmDNSDiscoveryAgent;
import com.limelight.nvstream.mdns.MdnsComputer;
import com.limelight.nvstream.mdns.MdnsDiscoveryAgent;
import com.limelight.nvstream.mdns.MdnsDiscoveryListener;
import com.limelight.nvstream.mdns.NsdManagerDiscoveryAgent;

import org.json.JSONObject;

import java.net.InetAddress;
import java.security.cert.CertificateException;
import java.security.cert.X509Certificate;
import java.util.ArrayDeque;
import java.util.HashSet;
import java.util.Set;

/**
 * Uygulama kapalı ya da arka plandayken şarj gücünü PC'ye bildiren ön plan servisi (/charge/v1, belge 7.1).
 * Ekran açmaz, mod değiştirmez, yayın başlatmaz. Kararlar {@link ChargePolicy} içindedir; tüm durum ana iş parçacığındadır.
 */
public final class ChargeLinkService extends Service {
    public static final String PREF_ENABLED = "checkbox_background_charge";
    private static final String ACTION_OFF = "com.limelight.deck.CHARGE_OFF", CHANNEL = "myg_charge";
    private static final int NOTIFICATION = 4820;
    private static final long HANDSHAKE_MS = 20_000, DISCOVERY_MS = 10_000, WAKE_MS = 60_000;
    private static final int MDNS_QUERY_MS = 1_000;

    /** Çalışan servis; durmaya karar verildiği anda null olur. */
    private static ChargeLinkService running;

    private final Handler handler = new Handler(Looper.getMainLooper());
    private ChargeLinkStore store;
    private ChargeReporter reporter;
    private PowerManager power;
    private PowerManager.WakeLock wake;
    private ConnectivityManager network;
    private boolean foreground, plugged;

    // Oturum
    private DeckClient client;
    private String address, uuid;
    private boolean subscribed;

    // Bağlanma turu: bilinen adresler sırayla, sonra mDNS ile bulunanlar denenir; olmazsa artan aralıkla beklenir
    private final ArrayDeque<String> queue = new ArrayDeque<>();
    private final Set<String> tried = new HashSet<>();
    private boolean inRound, searched, retryPending;
    private MdnsDiscoveryAgent discovery;
    private int failures;

    // ---- Uygulamanın geri kalanı ----

    /** Uygulama öndeyken ya da sistem izin verdiğinde (açılış, güncelleme) çağrılır; başlatılamazsa sonraki açılış dener. */
    static void startIfWanted(Context c, boolean appOpened) {
        if (running != null) return;
        ChargeLinkStore s = new ChargeLinkStore(c);
        if (!ChargePolicy.shouldRun(enabled(c), s.uuid() != null, s.paused(), appOpened)) return;
        try {
            ContextCompat.startForegroundService(c, new Intent(c, ChargeLinkService.class));
        } catch (RuntimeException e) {
            LimeLog.warning("Şarj servisi başlatılamadı: " + e);
        }
    }

    /** PC mod oturumunda şarj ölçümünü istedi ya da bıraktı. */
    public static void onModeSubscribe(Context c, ComputerDetails pc, boolean enabled, boolean background) {
        if (pc == null || pc.uuid == null) return;
        ChargeLinkStore s = new ChargeLinkStore(c);
        switch (ChargePolicy.onModeSubscribe(enabled, background, s.isPc(pc.uuid))) {
            case SAVE:
                if (pc.serverCert == null || pc.activeAddress == null) return;
                try {
                    s.save(pc);
                } catch (CertificateException e) {
                    LimeLog.warning("Şarj için PC saklanamadı: " + e);
                    return;
                }
                if (running != null) running.targetChanged();
                else if (AppForeground.isVisible()) startIfWanted(c, false);
                break;
            case PAUSE:
                s.setPaused(true);
                if (running != null) running.quit();
                break;
            case FORGET:
                forget(c, pc.uuid);
                break;
            default:
                break;
        }
    }

    /** PC uygulamadan kaldırıldı. Her iş parçacığından çağrılabilir. */
    public static void forget(Context c, String uuid) {
        Context app = c.getApplicationContext();
        new Handler(Looper.getMainLooper()).post(() -> {
            ChargeLinkStore s = new ChargeLinkStore(app);
            if (!s.isPc(uuid)) return;
            s.clear();
            if (running != null) running.quit();
        });
    }

    /** Mod oturumu rapor vermeye başladı ya da bıraktı. */
    static void modeLinkChanged() { if (running != null) running.update(); }

    /** Bildirim izni sonradan verildiyse çalışan servisin bildirimi görünür olsun. */
    public static void refreshNotification() { if (running != null) running.goForeground(); }

    /** Arka plan raporu kullanılıyor mu; bildirim izni yalnız o zaman istenir. */
    public static boolean isWanted(Context c) { return enabled(c) && new ChargeLinkStore(c).uuid() != null; }

    private static boolean enabled(Context c) {
        return PreferenceManager.getDefaultSharedPreferences(c).getBoolean(PREF_ENABLED, true);
    }

    // ---- Servis ----

    private final BroadcastReceiver receiver = new BroadcastReceiver() {
        @Override public void onReceive(Context c, Intent i) {
            String action = i.getAction();
            if (Intent.ACTION_SCREEN_ON.equals(action)) retryNow();
            else if (Intent.ACTION_SCREEN_OFF.equals(action)) update();
            else if (Intent.ACTION_BATTERY_CHANGED.equals(action)) onBattery(i);
        }
    };

    private final ConnectivityManager.NetworkCallback networkCallback = new ConnectivityManager.NetworkCallback() {
        @Override public void onAvailable(@NonNull Network n) { handler.post(() -> retryNow()); }
    };

    private final SharedPreferences.OnSharedPreferenceChangeListener settings = (p, key) -> {
        if (PREF_ENABLED.equals(key) && !enabled(this)) quit();
    };

    private final Runnable retry = () -> { retryPending = false; update(); };
    private final Runnable handshakeTimeout = () -> {
        if (client != null) client.abort();
        onDropped(0);
    };
    private final Runnable discoveryTimeout = () -> { stopDiscovery(); tryNext(); };

    @Override public void onCreate() {
        super.onCreate();
        // İlk iş: ön plana geçmeden durdurulan servis uygulamayı çökertir
        foreground = goForeground();
        running = this;
        store = new ChargeLinkStore(this);
        uuid = store.uuid();
        reporter = new ChargeReporter(this, this::send);
        power = (PowerManager) getSystemService(Context.POWER_SERVICE);
        wake = power.newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "MyG:charge");
        wake.setReferenceCounted(false);
        network = (ConnectivityManager) getSystemService(Context.CONNECTIVITY_SERVICE);

        Intent battery = registerReceiver(null, new IntentFilter(Intent.ACTION_BATTERY_CHANGED));
        plugged = battery != null && isPlugged(battery);
        // Fiş, POWER_CONNECTED yerine BATTERY_CHANGED'den izlenir: ilki geldiğinde pil ölçümü henüz yenilenmemiş olabilir
        IntentFilter f = new IntentFilter(Intent.ACTION_BATTERY_CHANGED);
        f.addAction(Intent.ACTION_SCREEN_ON);
        f.addAction(Intent.ACTION_SCREEN_OFF);
        ContextCompat.registerReceiver(this, receiver, f, ContextCompat.RECEIVER_NOT_EXPORTED);
        network.registerNetworkCallback(new NetworkRequest.Builder()
                .addTransportType(NetworkCapabilities.TRANSPORT_WIFI)
                .addTransportType(NetworkCapabilities.TRANSPORT_ETHERNET).build(), networkCallback);
        PreferenceManager.getDefaultSharedPreferences(this).registerOnSharedPreferenceChangeListener(settings);
    }

    @Override public int onStartCommand(Intent intent, int flags, int startId) {
        if (intent != null && ACTION_OFF.equals(intent.getAction())) {
            PreferenceManager.getDefaultSharedPreferences(this).edit().putBoolean(PREF_ENABLED, false).apply();
            quit();
            return START_NOT_STICKY;
        }
        if (!foreground || !ChargePolicy.shouldRun(enabled(this), store.uuid() != null, store.paused(), true)) {
            quit();
            return START_NOT_STICKY;
        }
        update();
        return START_STICKY;
    }

    @Override public void onDestroy() {
        if (running == this) running = null;
        closeSession();
        handler.removeCallbacksAndMessages(null);
        unregisterReceiver(receiver);
        network.unregisterNetworkCallback(networkCallback);
        PreferenceManager.getDefaultSharedPreferences(this).unregisterOnSharedPreferenceChangeListener(settings);
        super.onDestroy();
    }

    @Override public IBinder onBind(Intent intent) { return null; }

    private void quit() {
        if (running == this) running = null;
        closeSession();
        stopSelf();
    }

    private boolean goForeground() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            NotificationChannel ch = new NotificationChannel(CHANNEL, getString(R.string.myg_charge_channel), NotificationManager.IMPORTANCE_MIN);
            ch.setShowBadge(false);
            ((NotificationManager) getSystemService(Context.NOTIFICATION_SERVICE)).createNotificationChannel(ch);
        }
        PendingIntent off = PendingIntent.getService(this, 0, new Intent(this, ChargeLinkService.class).setAction(ACTION_OFF),
                PendingIntent.FLAG_UPDATE_CURRENT | (Build.VERSION.SDK_INT >= Build.VERSION_CODES.M ? PendingIntent.FLAG_IMMUTABLE : 0));
        Notification n = new NotificationCompat.Builder(this, CHANNEL)
                .setSmallIcon(R.drawable.ic_stat_charge)
                .setContentTitle(getString(R.string.myg_charge_notification))
                .setPriority(NotificationCompat.PRIORITY_MIN)
                .setSilent(true)
                .setShowWhen(false)
                .setOngoing(true)
                .addAction(0, getString(R.string.myg_charge_off), off)
                .build();
        try {
            // specialUse Android 14'te geldi; öncesinde tür verilmez
            ServiceCompat.startForeground(this, NOTIFICATION, n,
                    Build.VERSION.SDK_INT >= Build.VERSION_CODES.UPSIDE_DOWN_CAKE ? ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE : 0);
            return true;
        } catch (RuntimeException e) {   // arka plandan başlatma engeli
            LimeLog.warning("Şarj servisi ön plana alınamadı: " + e);
            return false;
        }
    }

    // ---- Durum ----

    private static boolean isPlugged(Intent battery) { return battery.getIntExtra(BatteryManager.EXTRA_PLUGGED, 0) != 0; }

    private boolean screenOn() { return power.isInteractive(); }

    private void onBattery(Intent battery) {
        boolean now = isPlugged(battery);
        if (now == plugged) return;
        plugged = now;
        reporter.reportNow();   // ekran kapalı ve fiş çekildiyse oturum kapanmadan son durum gitsin
        if (now) retryNow(); else update();
    }

    /** Ekran, fiş, mod oturumu ya da abonelik değişti: oturumu ve raporu olması gereken hale getirir. */
    private void update() {
        if (running != this) return;
        boolean screen = screenOn();
        long period = ChargePolicy.reportPeriod(screen, plugged);
        if (period == 0) { closeSession(); return; }
        if (!ChargePolicy.needsWakeLock(screen, plugged)) releaseWake();
        if (client == null && !inRound && !retryPending) beginRound();
        if (ChargePolicy.serviceReports(subscribed, ModeLink.isReporting(), period)) {
            renewWake();
            reporter.start(period);
        } else {
            reporter.stop();
        }
    }

    /** Koşullar düzeldi (ağ, ekran, fiş): bekleme sıfırlanır. */
    private void retryNow() {
        failures = 0;
        cancelRetry();
        update();
    }

    private void targetChanged() {
        String now = store.uuid();
        if (now != null && !now.equalsIgnoreCase(uuid)) { closeSession(); uuid = now; }
        retryNow();
    }

    private void send(JSONObject report) {
        renewWake();
        if (client != null) client.reportCharge(report);
    }

    private void closeSession() {
        inRound = false;
        subscribed = false;
        cancelRetry();
        stopDiscovery();
        handler.removeCallbacks(handshakeTimeout);
        reporter.stop();
        if (client != null) client.stop();
        client = null;
        releaseWake();
    }

    private void cancelRetry() { retryPending = false; handler.removeCallbacks(retry); }

    /** Süre sınırlı; oturum ya da deneme sürdükçe yenilenir. */
    private void renewWake() { if (ChargePolicy.needsWakeLock(screenOn(), plugged)) wake.acquire(WAKE_MS); }
    private void releaseWake() { if (wake.isHeld()) wake.release(); }

    // ---- Bağlanma ----

    private void beginRound() {
        inRound = true;
        searched = false;
        tried.clear();
        queue.clear();
        queue.addAll(store.addresses());
        tryNext();
    }

    private void tryNext() {
        if (!inRound || client != null) return;
        renewWake();
        boolean lan = hasLan();
        for (String a; (a = queue.poll()) != null; ) {
            if (tried.contains(a)) continue;
            if (!lan && !ComputerManagerService.isOnUsbTether(a)) continue;   // mobil veriden denenmez
            tried.add(a);
            if (connect(a)) return;
        }
        if (discovery != null) return;   // arama sürüyor
        if (!searched && lan) { searched = true; startDiscovery(); return; }
        inRound = false;
        if (store.paused()) { quit(); return; }   // PC en son istememişti ve şimdi sorulamadı
        scheduleRetry();
    }

    private boolean connect(String a) {
        X509Certificate cert = store.cert();
        if (cert == null) return false;
        try {
            client = new DeckClient(a, cert, new AndroidCryptoProvider(this), BuildConfig.VERSION_NAME, "tablet", events, DeckClient.CHARGE_PATH);
            address = a;
            client.start();
            handler.postDelayed(handshakeTimeout, HANDSHAKE_MS);
            return true;
        } catch (Exception e) {
            LimeLog.warning("Şarj oturumu açılamadı: " + e);
            client = null;
            return false;
        }
    }

    private void onDropped(int httpCode) {
        handler.removeCallbacks(handshakeTimeout);
        boolean was = subscribed;
        client = null;
        subscribed = false;
        reporter.stop();
        if (httpCode == 403) { unpaired(); return; }
        if (was) scheduleRetry(); else tryNext();
    }

    private void unpaired() {
        LimeLog.info("PC bu cihazı tanımıyor (eşleşme kaldırılmış); arka plan şarj raporu durdu");
        store.clear();
        quit();
    }

    private void scheduleRetry() {
        long delay = ChargePolicy.retryDelay(failures++);
        if (delay < WAKE_MS) renewWake(); else releaseWake();
        cancelRetry();
        retryPending = true;
        handler.postDelayed(retry, delay);
    }

    private final DeckClient.Listener events = new DeckClient.Listener() {
        @Override public void onChargeSubscribe(boolean enabled, boolean background) {
            handler.removeCallbacks(handshakeTimeout);
            store.setPaused(!enabled);
            if (!enabled) { quit(); return; }
            store.setWorking(address);
            failures = 0;
            subscribed = true;
            inRound = false;
            stopDiscovery();
            update();
        }
        @Override public void onDropped(int httpCode) { ChargeLinkService.this.onDropped(httpCode); }
        @Override public void onError(String code, String message) { if (!subscribed && "forbidden".equals(code)) unpaired(); }
        @Override public void onStatus(String status, boolean connected) { }
        @Override public void onReady(JSONObject ready) { }
        @Override public void onProfile(JSONObject profile) { }
        @Override public void onTelemetrySnapshot(JSONObject payload) { }
        @Override public void onTelemetryDelta(JSONObject payload) { }
        @Override public void onShortcuts(JSONObject payload) { }
    };

    // ---- Ağ ----

    /** Wi-Fi ya da Ethernet var mı. */
    private boolean hasLan() {
        for (Network n : network.getAllNetworks()) {
            NetworkCapabilities c = network.getNetworkCapabilities(n);
            if (c != null && (c.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) || c.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET))) return true;
        }
        return false;
    }

    /** Adres değişmiş olabilir. Bulunan her PC denenir; doğru PC'yi sabitlenen sertifika belirler. */
    private void startDiscovery() {
        MdnsDiscoveryListener found = new MdnsDiscoveryListener() {
            @Override public void notifyComputerAdded(MdnsComputer pc) { handler.post(() -> onFound(pc)); }
            @Override public void notifyDiscoveryFailure(Exception e) { LimeLog.warning("Şarj için PC araması başarısız: " + e); }
        };
        try {
            discovery = Build.VERSION.SDK_INT >= Build.VERSION_CODES.UPSIDE_DOWN_CAKE
                    ? new NsdManagerDiscoveryAgent(getApplicationContext(), found)
                    : new JmDNSDiscoveryAgent(getApplicationContext(), found);
            discovery.startDiscovery(MDNS_QUERY_MS);
        } catch (RuntimeException e) {
            LimeLog.warning("Şarj için PC araması başlatılamadı: " + e);
        }
        handler.postDelayed(discoveryTimeout, DISCOVERY_MS);
    }

    private void onFound(MdnsComputer pc) {
        if (!inRound || discovery == null) return;
        for (InetAddress a : new InetAddress[]{pc.getLocalAddress(), pc.getIpv6Address()})
            if (a != null) queue.add(a.getHostAddress());
        tryNext();
    }

    private void stopDiscovery() {
        handler.removeCallbacks(discoveryTimeout);
        if (discovery == null) return;
        try {
            discovery.stopDiscovery();
        } catch (RuntimeException e) {
            LimeLog.warning("PC araması durdurulamadı: " + e);
        }
        discovery = null;
    }
}
