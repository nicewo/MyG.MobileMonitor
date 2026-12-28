package com.limelight.deck;

import android.annotation.SuppressLint;
import android.app.Notification;
import android.app.NotificationChannel;
import android.app.NotificationManager;
import android.app.PendingIntent;
import android.app.Service;
import android.content.Context;
import android.content.Intent;
import android.content.pm.ServiceInfo;
import android.media.AudioFocusRequest;
import android.media.AudioManager;
import android.net.wifi.WifiManager;
import android.os.Build;
import android.os.Handler;
import android.os.IBinder;
import android.os.Looper;
import android.os.PowerManager;
import android.os.SystemClock;
import android.util.Base64;

import androidx.core.app.NotificationCompat;
import androidx.core.app.ServiceCompat;
import androidx.core.content.ContextCompat;

import com.limelight.LimeLog;
import com.limelight.R;
import com.limelight.binding.crypto.AndroidCryptoProvider;
import com.limelight.computers.ComputerManagerService;

import java.io.ByteArrayInputStream;
import java.security.cert.CertificateFactory;
import java.security.cert.X509Certificate;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.TimeUnit;

import okhttp3.OkHttpClient;
import okhttp3.Request;
import okhttp3.Response;
import okhttp3.WebSocket;
import okhttp3.WebSocketListener;
import okio.ByteString;

/**
 * Deck modunda PC sesini tablette çalan ön plan servisi (/audio/v1, belge 7.4). Deck ekranı kapansa da sürer. Sesin hangi
 * tablette olduğuna PC karar verir: servis yalnız "Tablet" seçilince başlar, PC oturumu 1008 ile kapatınca durur.
 * Ses verisi dışındaki tüm durum ana iş parçacığındadır.
 */
public final class PcAudioService extends Service {
    private static final String ACTION_RELEASE = "com.limelight.deck.AUDIO_TO_PC", CHANNEL = "myg_pc_audio";
    private static final int NOTIFICATION = 4821;
    /** PC sesi başka yere verdi ya da bu tableti artık seçili saymıyor. */
    private static final int CLOSE_NOT_YOURS = 1008;
    /** Ping yanıtsız kalırsa kopma en geç 2 sn'de anlaşılır. */
    private static final long PING_MS = 1_000, CONNECT_MS = 1_500, ANSWER_MS = 3_000;
    /** PC sesi 30 sn'de geri alır, seçimi 10 dakika hatırlar; sonrasında denemenin anlamı yoktur. */
    private static final long SLOW_AFTER_MS = 30_000, GIVE_UP_MS = 600_000;

    private static PcAudioService running;

    private final Handler handler = new Handler(Looper.getMainLooper());
    private final PcAudioPlayer player = new PcAudioPlayer();
    private AudioManager audio;
    private AudioFocusRequest focusRequest;   // API 26+
    private PowerManager.WakeLock wake;
    private WifiManager.WifiLock wifi;
    private boolean foreground, quitting;

    private OkHttpClient http;
    private volatile WebSocket socket;
    private String uuid, cert, address;
    private boolean connected, onCable;
    private final List<String> queue = new ArrayList<>();
    private int tries;
    private long lostAt;

    // ---- Uygulamanın geri kalanı ----

    static boolean isRunning() { return running != null; }

    /** Uygulama öndeyken çağrılır. @return false: Android servisi başlatmadı */
    static boolean start(Context c, String uuid, String address, String certBase64) {
        try {
            ContextCompat.startForegroundService(c, new Intent(c, PcAudioService.class)
                    .putExtra(DeckActivity.EXTRA_UUID, uuid).putExtra(DeckActivity.EXTRA_ADDRESS, address).putExtra(DeckActivity.EXTRA_CERT, certBase64));
            return true;
        } catch (RuntimeException e) {
            LimeLog.warning("Ses servisi başlatılamadı: " + e);
            return false;
        }
    }

    /**
     * Monitör moduna geçiliyor, ses artık yayından gelecek. Oturum bilerek kapatılmış sayılmasın diye kesilir: PC, yayın
     * başlayana kadar "yalnız tablet" seçimini korur.
     */
    static void stopForMonitor() {
        PcAudioService s = running;
        if (s == null) return;
        if (s.socket != null) s.socket.cancel();
        s.quit();
    }

    /** Bildirim izni sonradan verildi. */
    static void refreshNotification() { if (running != null) running.goForeground(); }

    // ---- Servis ----

    @Override public void onCreate() {
        super.onCreate();
        foreground = goForeground();   // ilk iş: ön plana geçmeden durdurulan servis uygulamayı çökertir
        running = this;
        audio = (AudioManager) getSystemService(Context.AUDIO_SERVICE);
    }

    @Override public int onStartCommand(Intent intent, int flags, int startId) {
        if (intent != null && ACTION_RELEASE.equals(intent.getAction())) { release(); return START_NOT_STICKY; }
        foreground = goForeground();   // çalışan servise gelen her başlatma isteği de bunu bekler
        if (!foreground || intent == null || !begin(intent)) quit();
        return START_NOT_STICKY;   // süreç ölürse kendiliğinden dönmez; PC sesi 30 sn'de geri alır
    }

    @SuppressLint("WakelockTimeout")   // servis sürdükçe gerekir, onDestroy bırakır
    private boolean begin(Intent i) {
        String newUuid = i.getStringExtra(DeckActivity.EXTRA_UUID), newCert = i.getStringExtra(DeckActivity.EXTRA_CERT), start = i.getStringExtra(DeckActivity.EXTRA_ADDRESS);
        if (newCert == null || start == null || quitting) return false;
        boolean same = http != null && newCert.equals(cert);
        if (same && connected) return true;
        if (!same) {
            try {
                X509Certificate pinned = (X509Certificate) CertificateFactory.getInstance("X.509")
                        .generateCertificate(new ByteArrayInputStream(Base64.decode(newCert, Base64.NO_WRAP)));
                http = DeckClient.newHttp(pinned, new AndroidCryptoProvider(this))
                        .connectTimeout(CONNECT_MS, TimeUnit.MILLISECONDS)
                        .readTimeout(ANSWER_MS, TimeUnit.MILLISECONDS)   // yalnız el sıkışma; açık oturumda ping geçerlidir
                        .pingInterval(PING_MS, TimeUnit.MILLISECONDS).build();
            } catch (Exception e) {
                LimeLog.warning("PC sesi için bağlantı hazırlanamadı: " + e);
                return false;
            }
        }
        dropSocket();
        uuid = newUuid;
        cert = newCert;
        address = start;
        onCable = ComputerManagerService.isOnUsbTether(start);
        if (wake == null) {
            wake = ((PowerManager) getSystemService(Context.POWER_SERVICE)).newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "MyG:pcaudio");
            wake.acquire();
            wifi = ((WifiManager) getApplicationContext().getSystemService(Context.WIFI_SERVICE)).createWifiLock(WifiManager.WIFI_MODE_FULL_HIGH_PERF, "MyG:pcaudio");
            wifi.acquire();
            player.start();
            requestFocus();
        }
        lostAt = SystemClock.elapsedRealtime();
        tries = 0;
        queue.clear();
        connect();
        return true;
    }

    /** "PC'ye ver": PC oturumun kapanışını görünce sesi hemen geri alır. Bağlı değilse kendi süresinde alır. */
    private void release() {
        WebSocket ws = socket;
        if (ws != null && !ws.close(1000, "PC'ye verildi")) ws.cancel();
        quit();
    }

    private void quit() {
        quitting = true;
        if (running == this) running = null;
        socket = null;
        handler.removeCallbacksAndMessages(null);
        player.stop();
        stopSelf();
    }

    @Override public void onDestroy() {
        WebSocket ws = socket;
        if (ws != null) ws.cancel();   // sistem durdurdu; bilerek kapatılan oturum burada zaten null'dır
        quit();
        abandonFocus();
        if (wake != null) { wake.release(); wifi.release(); }
        super.onDestroy();
    }

    @Override public IBinder onBind(Intent intent) { return null; }

    private boolean goForeground() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            NotificationChannel ch = new NotificationChannel(CHANNEL, getString(R.string.myg_pc_audio_channel), NotificationManager.IMPORTANCE_LOW);
            ch.setShowBadge(false);
            ((NotificationManager) getSystemService(Context.NOTIFICATION_SERVICE)).createNotificationChannel(ch);
        }
        int immutable = Build.VERSION.SDK_INT >= Build.VERSION_CODES.M ? PendingIntent.FLAG_IMMUTABLE : 0;
        PendingIntent toPc = PendingIntent.getService(this, 0, new Intent(this, PcAudioService.class).setAction(ACTION_RELEASE), PendingIntent.FLAG_UPDATE_CURRENT | immutable);
        Intent launch = getPackageManager().getLaunchIntentForPackage(getPackageName());
        NotificationCompat.Builder b = new NotificationCompat.Builder(this, CHANNEL)
                .setSmallIcon(R.drawable.ic_strip_speaker)
                .setContentTitle(getString(connected ? R.string.myg_pc_audio_playing : R.string.myg_pc_audio_connecting))
                .setPriority(NotificationCompat.PRIORITY_LOW)
                .setCategory(NotificationCompat.CATEGORY_TRANSPORT)
                .setVisibility(NotificationCompat.VISIBILITY_PUBLIC)
                .setSilent(true)
                .setShowWhen(false)
                .setOngoing(true)
                .addAction(0, getString(R.string.myg_pc_audio_release), toPc);
        if (launch != null) b.setContentIntent(PendingIntent.getActivity(this, 0, launch, PendingIntent.FLAG_UPDATE_CURRENT | immutable));
        Notification n = b.build();
        try {
            ServiceCompat.startForeground(this, NOTIFICATION, n, Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q ? ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PLAYBACK : 0);
            return true;
        } catch (RuntimeException e) {   // arka plandan başlatma engeli
            LimeLog.warning("Ses servisi ön plana alınamadı: " + e);
            return false;
        }
    }

    // ---- Bağlantı ----

    private final Runnable connect = this::connect;

    private void connect() {
        if (quitting || socket != null) return;
        if (queue.isEmpty()) {
            List<String> known = new ArrayList<>();
            SessionState s = ModeLink.session();
            if (s != null) known.addAll(s.addresses);
            known.addAll(PcAddresses.load(this, uuid));
            queue.addAll(PcAddresses.order(address, onCable && !ComputerManagerService.isOnUsbTether(address), known));
        }
        String a = queue.remove(0);
        tries++;
        socket = http.newWebSocket(new Request.Builder().url(DeckClient.urlOf(a, DeckClient.AUDIO_PATH)).build(), new WebSocketListener() {
            @Override public void onOpen(WebSocket ws, Response response) { handler.post(() -> opened(ws, a)); }
            @Override public void onMessage(WebSocket ws, ByteString data) { if (ws == socket) player.offer(data.toByteArray()); }
            @Override public void onClosing(WebSocket ws, int code, String reason) {
                ws.close(1000, null);
                handler.post(() -> dropped(ws, code == CLOSE_NOT_YOURS, reason));
            }
            @Override public void onFailure(WebSocket ws, Throwable t, Response response) {
                handler.post(() -> dropped(ws, response != null && response.code() == 403, String.valueOf(t)));
            }
        });
    }

    private void opened(WebSocket ws, String a) {
        if (ws != socket) return;
        LimeLog.info("PC sesi bağlandı");
        connected = true;
        address = a;
        onCable = ComputerManagerService.isOnUsbTether(a);
        tries = 0;
        queue.clear();
        SessionState s = ModeLink.session();
        if (s != null && !s.addresses.isEmpty()) PcAddresses.save(this, uuid, s.addresses);   // arka planda mod oturumu kapalıdır, kopunca buradan okunur
        goForeground();
    }

    private void dropped(WebSocket ws, boolean refused, String why) {
        if (ws != socket) return;
        LimeLog.info("PC sesi kesildi: " + why);
        socket = null;
        if (refused) { quit(); return; }
        player.pause();
        long now = SystemClock.elapsedRealtime();
        if (connected) {
            connected = false;
            lostAt = now;
            goForeground();
        }
        long away = now - lostAt;
        if (away >= GIVE_UP_MS) { quit(); return; }
        // Önce bütün adresler ara vermeden denenir
        handler.postDelayed(connect, away > SLOW_AFTER_MS ? 5_000 : tries == 0 || !queue.isEmpty() ? 200 : 1_000);
    }

    private void dropSocket() {
        handler.removeCallbacks(connect);
        WebSocket ws = socket;
        socket = null;
        connected = false;
        if (ws != null) ws.cancel();
    }

    // ---- Ses odağı ----

    private final Runnable retryFocus = this::requestFocus;

    private final AudioManager.OnAudioFocusChangeListener focus = change -> handler.post(() -> onFocus(change));

    private void onFocus(int change) {
        if (quitting) return;
        switch (change) {
            case AudioManager.AUDIOFOCUS_GAIN:
                player.setVolume(1);
                player.setSilenced(false);
                break;
            case AudioManager.AUDIOFOCUS_LOSS_TRANSIENT:            // arama
                player.setSilenced(true);
                break;
            case AudioManager.AUDIOFOCUS_LOSS_TRANSIENT_CAN_DUCK:   // bildirim sesi
                player.setVolume(0.3f);
                break;
            case AudioManager.AUDIOFOCUS_LOSS:                      // tablette başka bir oynatıcı başladı: PC sessiz kalmasın
                release();
                break;
            default:
                break;
        }
    }

    @SuppressWarnings("deprecation")
    private void requestFocus() {
        int r;
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            if (focusRequest == null) focusRequest = new AudioFocusRequest.Builder(AudioManager.AUDIOFOCUS_GAIN)
                    .setAudioAttributes(PcAudioPlayer.ATTRIBUTES).setAcceptsDelayedFocusGain(true).setOnAudioFocusChangeListener(focus).build();
            r = audio.requestAudioFocus(focusRequest);
        } else r = audio.requestAudioFocus(focus, AudioManager.STREAM_MUSIC, AudioManager.AUDIOFOCUS_GAIN);
        player.setSilenced(r != AudioManager.AUDIOFOCUS_REQUEST_GRANTED);
        if (r == AudioManager.AUDIOFOCUS_REQUEST_FAILED) handler.postDelayed(retryFocus, 3_000);   // arama sürüyor
    }

    @SuppressWarnings("deprecation")
    private void abandonFocus() {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) { if (focusRequest != null) audio.abandonAudioFocusRequest(focusRequest); }
        else audio.abandonAudioFocus(focus);
    }
}
