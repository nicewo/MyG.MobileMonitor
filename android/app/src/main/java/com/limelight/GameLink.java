package com.limelight;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.SharedPreferences;
import android.graphics.Color;
import android.net.ConnectivityManager;
import android.net.Network;
import android.net.NetworkCapabilities;
import android.net.NetworkRequest;
import android.net.wifi.WifiManager;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;
import android.text.TextUtils;
import android.view.Gravity;
import android.view.View;
import android.widget.FrameLayout;
import android.widget.TextView;
import android.widget.Toast;

import com.limelight.binding.PlatformBinding;
import com.limelight.computers.ComputerManagerService;
import com.limelight.deck.ModeLink;
import com.limelight.deck.SessionState;
import com.limelight.nvstream.http.ComputerDetails;
import com.limelight.nvstream.http.LimelightCryptoProvider;
import com.limelight.nvstream.http.NvHTTP;
import com.limelight.nvstream.http.PairingManager;
import com.limelight.nvstream.mdns.JmDNSDiscoveryAgent;
import com.limelight.nvstream.mdns.MdnsComputer;
import com.limelight.nvstream.mdns.MdnsDiscoveryAgent;
import com.limelight.nvstream.mdns.MdnsDiscoveryListener;
import com.limelight.nvstream.mdns.NsdManagerDiscoveryAgent;
import com.limelight.preferences.PreferenceConfiguration;

import java.io.IOException;
import java.net.InetSocketAddress;
import java.net.Socket;
import java.security.cert.X509Certificate;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.HashSet;
import java.util.List;
import java.util.Set;
import java.util.concurrent.Executors;
import java.util.concurrent.ScheduledExecutorService;
import java.util.concurrent.TimeUnit;

/**
 * Yayın ekranını ağ değişimlerinde ayakta tutar (belge 7.3): kablo çekilince Wi-Fi'ye, takılınca kabloya geçer, kısa Wi-Fi
 * kopmalarında aynı yoldan yeniden bağlanır. Kararları {@link LinkRoaming} verir. PC'nin kimliği her adreste eşleştirme
 * sertifikasıyla doğrulanır; adresler yalnız ipucudur. Aksi yazmıyorsa çağrılar ana iş parçacığındadır.
 */
final class GameLink {
    /** Android, USB ağının (tethering) kapanmasını {@link ConnectivityManager.NetworkCallback} ile bildirmez; arayüz yoklanır. */
    private static final long POLL_MS = 500;
    private static final long CONNECT_MS = 10_000;
    private static final int PROBE_MS = 1_000, MDNS_QUERY_MS = 1_000;
    private static final int MAX_ADDRESSES = 8;
    private static final String PREFS = "myg_link", USB_STATE = "android.hardware.usb.action.USB_STATE";

    private final Game game;
    private final PreferenceConfiguration prefs;
    private final String pcUuid, uniqueId;
    private final int port, httpsPort;
    private final X509Certificate cert;
    private final LimelightCryptoProvider crypto;
    private final LinkRoaming roaming;
    private final Handler main = new Handler(Looper.getMainLooper());
    private final ScheduledExecutorService poller = Executors.newSingleThreadScheduledExecutor();
    private final ConnectivityManager network;
    private final SharedPreferences store;
    private final FrameLayout overlay;
    private final TextView overlayText;

    private volatile String address;                                // yayının adresi
    private volatile List<String> reported;                         // PC'nin bildirdikleri (son oturumdan saklananlar dahil)
    private final List<String> others = new ArrayList<>();          // yayının başladığı adres ve mDNS ile bulunanlar
    private int wifiMaxKbps;
    private int generation;                                         // eski denemelerin sonucu yok sayılır
    private boolean connecting, checkingCable, wifiOffShown, stopped;
    private Network wifi, streamNetwork;
    private MdnsDiscoveryAgent mdns;

    private final Runnable attempt = this::attempt;
    private final Runnable watchdog = this::onNoAnswer;
    private final Runnable suspendTimeout = this::onSuspendTimeout;

    private final ConnectivityManager.NetworkCallback wifiCallback = new ConnectivityManager.NetworkCallback() {
        @Override public void onAvailable(Network n) { main.post(() -> onWifi(n)); }
        @Override public void onLost(Network n) { main.post(() -> onWifiLost(n)); }
    };

    private final BroadcastReceiver usbReceiver = new BroadcastReceiver() {
        @Override public void onReceive(Context context, Intent intent) {
            if (isInitialStickyBroadcast()) return;   // yayın başlarken zaten takılıydı
            roaming.onUsb(intent.getBooleanExtra("connected", false), now());
        }
    };

    GameLink(Game game, FrameLayout root, PreferenceConfiguration prefs, String pcUuid, String uniqueId, String address, int port, int httpsPort, X509Certificate cert) {
        this.game = game;
        this.prefs = prefs;
        this.pcUuid = pcUuid;
        this.uniqueId = uniqueId;
        this.address = address;
        this.port = port;
        this.httpsPort = httpsPort;
        this.cert = cert;
        crypto = PlatformBinding.getCryptoProvider(game);
        roaming = new LinkRoaming(prefs.returnToCable);
        store = game.getSharedPreferences(PREFS, Context.MODE_PRIVATE);
        String saved = pcUuid == null ? "" : store.getString(pcUuid, "");
        reported = saved.isEmpty() ? Collections.<String>emptyList() : Arrays.asList(saved.split(","));
        others.add(address);

        overlayText = new TextView(game);
        overlayText.setTextColor(game.getResources().getColor(R.color.myg_text));
        overlayText.setTextSize(20);
        overlay = new FrameLayout(game);
        overlay.setBackgroundColor(Color.argb(0x99, 0, 0, 0));   // son kare altında karartılmış durur
        overlay.setClickable(true);                              // dokunmalar kopuk yayına gitmesin
        overlay.setVisibility(View.GONE);
        overlay.addView(overlayText, new FrameLayout.LayoutParams(FrameLayout.LayoutParams.WRAP_CONTENT, FrameLayout.LayoutParams.WRAP_CONTENT, Gravity.CENTER));
        root.addView(overlay, new FrameLayout.LayoutParams(FrameLayout.LayoutParams.MATCH_PARENT, FrameLayout.LayoutParams.MATCH_PARENT));

        network = (ConnectivityManager) game.getSystemService(Context.CONNECTIVITY_SERVICE);
        network.registerNetworkCallback(new NetworkRequest.Builder().addTransportType(NetworkCapabilities.TRANSPORT_WIFI).build(), wifiCallback);
        game.registerReceiver(usbReceiver, new IntentFilter(USB_STATE));
        poller.scheduleWithFixedDelay(this::poll, POLL_MS, POLL_MS, TimeUnit.MILLISECONDS);
    }

    private static long now() { return SystemClock.elapsedRealtime(); }

    // ---- Game'den gelenler ----

    /** Yeniden bağlanılıyor: hata penceresi ve bildirim gösterilmez. Her iş parçacığından çağrılabilir. */
    boolean isReconnecting() { return roaming.state() == LinkRoaming.State.RECONNECTING; }

    void onConnected() {
        if (stopped) return;
        boolean cable = ComputerManagerService.isOnUsbTether(address);
        connecting = false;
        main.removeCallbacks(watchdog);
        main.removeCallbacks(attempt);
        roaming.onConnected(cable, now());
        streamNetwork = cable ? null : wifi;
        stopMdns();
        overlay.setVisibility(View.GONE);
    }

    /** Bağlantı iş parçacığından gelir. */
    void onAttemptFailed(String stage, int errorCode) {
        LimeLog.warning("Yeniden bağlanma başarısız: " + stage + " (" + errorCode + ")");
        main.post(() -> {
            if (!connecting) return;
            connecting = false;
            main.removeCallbacks(watchdog);
            scheduleNext();
        });
    }

    /** Bağlantı iş parçacığından gelir. @return kopma burada ele alındı */
    boolean onTerminated(int errorCode) {
        if (!roaming.handles(errorCode)) return false;
        main.post(() -> {
            if (connecting && isReconnecting()) onAttemptFailed("connection", errorCode);
            else lost();
        });
        return true;
    }

    /** Yayın ekranı arkada kalıyor. @return true: ekran kapatılmasın, dönünce {@link #onSurface()} sürdürür */
    boolean suspend() {
        if (stopped || game.isFinishing()) return false;
        boolean already = roaming.state() == LinkRoaming.State.SUSPENDED;
        if (!roaming.suspend(now())) return false;
        if (already) return true;
        cancelAttempt();
        show(R.string.myg_link_reconnecting);
        game.dropStream();
        main.postDelayed(suspendTimeout, LinkRoaming.LIMIT_MS);
        return true;
    }

    void onSurface() {
        if (stopped || !roaming.resume(now())) return;
        main.removeCallbacks(suspendTimeout);
        scheduleNext();
    }

    /** Hata ekranındaki "Yeniden bağlan". */
    void retry() {
        if (stopped || !roaming.retry(now())) return;
        show(R.string.myg_link_reconnecting);
        scheduleNext();
    }

    /** Ekran kapanıyor ya da kullanıcı kesti: bir daha bağlanılmaz. */
    void stop() {
        if (stopped) return;
        stopped = true;
        roaming.stop();
        generation++;
        main.removeCallbacksAndMessages(null);
        poller.shutdownNow();
        stopMdns();
        overlay.setVisibility(View.GONE);
        try { network.unregisterNetworkCallback(wifiCallback); } catch (IllegalArgumentException ignored) { }
        try { game.unregisterReceiver(usbReceiver); } catch (IllegalArgumentException ignored) { }
    }

    // ---- Ağ değişimleri ----

    /** Arayüz listesi okunur; ana iş parçacığını bekletmesin diye ayrı iş parçacığında. */
    private void poll() {
        try {
            String current = address;
            boolean onTether = ComputerManagerService.isOnUsbTether(current);
            String cable = null;
            for (String a : reported) if (cable == null && ComputerManagerService.isOnUsbTether(a)) cable = a;
            String ready = cable;
            main.post(() -> onPoll(current, onTether, ready));
        } catch (RuntimeException e) {
            LimeLog.warning("Ağ yoklaması: " + e);   // tek hata zamanlayıcıyı durdurmasın
        }
    }

    private void onPoll(String polled, boolean onTether, String cable) {
        if (stopped) return;
        learnAddresses();
        boolean streaming = roaming.state() == LinkRoaming.State.STREAMING;
        if (streaming && roaming.isOnCable() && polled.equals(address)) {
            if (!onTether) lost();
            else warnIfWifiOff();
            return;
        }
        if (roaming.shouldReturnToCable(cable != null, now()) && !checkingCable) checkCable(cable);
    }

    private void onWifi(Network n) {
        if (stopped) return;
        wifi = n;
        if (isReconnecting() && !connecting) {   // beklenen ağ geldi: aralığı bekleme
            main.removeCallbacks(attempt);
            attempt();
        }
    }

    private void onWifiLost(Network n) {
        if (stopped) return;
        if (n.equals(wifi)) wifi = null;
        if (n.equals(streamNetwork) && !roaming.isOnCable()) lost();
    }

    private void warnIfWifiOff() {
        if (wifiOffShown) return;
        WifiManager w = (WifiManager) game.getApplicationContext().getSystemService(Context.WIFI_SERVICE);
        if (w == null || w.isWifiEnabled()) return;
        wifiOffShown = true;
        Toast.makeText(game, R.string.myg_link_wifi_off, Toast.LENGTH_LONG).show();
    }

    /** PC'nin adresleri kablo takılıyken öğrenilir ve bir sonraki yayın için saklanır. */
    private void learnAddresses() {
        SessionState s = ModeLink.session();
        if (s == null) return;
        wifiMaxKbps = s.wifiMaxKbps;
        List<String> a = s.addresses.size() > MAX_ADDRESSES ? s.addresses.subList(0, MAX_ADDRESSES) : s.addresses;
        if (a.isEmpty() || a.equals(reported)) return;
        reported = a;
        if (pcUuid != null) store.edit().putString(pcUuid, TextUtils.join(",", a)).apply();
    }

    // ---- Geçiş ----

    private void lost() {
        if (stopped || game.isFinishing()) return;
        boolean cable = roaming.isOnCable();
        if (!roaming.onLost(now())) return;
        LimeLog.info(cable ? "Kablo ağı gitti, Wi-Fi'ye geçiliyor" : "Yayının ağı gitti, yeniden bağlanılıyor");
        show(cable ? R.string.myg_link_to_wifi : R.string.myg_link_reconnecting);
        game.dropStream();
        scheduleNext();
    }

    /** Wi-Fi yayını kesilmeden önce kablodaki PC'nin yanıt verdiği doğrulanır. */
    private void checkCable(String cable) {
        checkingCable = true;
        new Thread(() -> {
            String found = findPc(Collections.singletonList(cable));
            main.post(() -> {
                checkingCable = false;
                if (stopped || game.isFinishing()) return;
                if (found == null) { roaming.cableNotReady(); return; }
                if (!roaming.beginReturn(now())) return;
                LimeLog.info("Kabloya geçiliyor");
                show(R.string.myg_link_to_cable);
                game.dropStream();
                connect(found);
            });
        }, "MyG-Cable").start();
    }

    private void scheduleNext() {
        if (stopped || !isReconnecting()) return;
        long delay = roaming.nextDelay(now());
        main.removeCallbacks(attempt);
        if (delay >= 0) { main.postDelayed(attempt, delay); return; }
        cancelAttempt();
        overlay.setVisibility(View.GONE);
        game.linkLost();
    }

    private void attempt() {
        if (stopped || !isReconnecting() || connecting) return;
        int mine = ++generation;
        String current = roaming.isOnCable() ? null : address;
        List<String> known = reported, more = new ArrayList<>(others);
        new Thread(() -> {
            Set<String> cable = new HashSet<>();
            for (List<String> l : Arrays.asList(known, more)) for (String a : l) if (ComputerManagerService.isOnUsbTether(a)) cable.add(a);
            String found = findPc(LinkRoaming.candidates(current, known, more, cable));
            main.post(() -> {
                if (stopped || mine != generation || !isReconnecting()) return;
                if (found != null) { connect(found); return; }
                startMdns();   // PC'nin adresi değişmiş olabilir
                scheduleNext();
            });
        }, "MyG-Roam").start();
    }

    private void connect(String found) {
        generation++;
        connecting = true;
        address = found;
        boolean cable = ComputerManagerService.isOnUsbTether(found);
        ModeLink.moveTo(found);
        main.postDelayed(watchdog, Math.min(CONNECT_MS, roaming.remaining(now())));
        game.connectTo(new ComputerDetails.AddressTuple(found, port),
                LinkRoaming.bitrate(cable, network.isActiveNetworkMetered(), prefs.bitrate, prefs.meteredBitrate, wifiMaxKbps));
    }

    /** Ağ denemenin ortasında gitti: yanıt beklenmez. */
    private void onNoAnswer() {
        if (stopped || !connecting) return;
        LimeLog.warning("Yeniden bağlanma yanıtsız kaldı");
        connecting = false;
        game.dropStream();
        scheduleNext();
    }

    private void onSuspendTimeout() { game.endSuspended(); }

    private void cancelAttempt() {
        generation++;
        connecting = false;
        main.removeCallbacks(attempt);
        main.removeCallbacks(watchdog);
        stopMdns();
    }

    /** Sırayla dener; ilk yanıt veren ve sertifikası eşleştirmedekiyle aynı olan adres. Ağ kullanır. */
    private String findPc(List<String> candidates) {
        for (String a : candidates) {
            try (Socket s = new Socket()) {
                s.connect(new InetSocketAddress(a, port), PROBE_MS);
            } catch (IOException | RuntimeException e) {
                continue;
            }
            try {
                NvHTTP http = new NvHTTP(new ComputerDetails.AddressTuple(a, port), httpsPort, uniqueId, cert, crypto);
                // Sertifika tutmazsa serverinfo şifresiz yoldan gelir ve PAIRED olmaz
                if (http.getPairState(http.getServerInfo(true)) == PairingManager.PairState.PAIRED) return a;
            } catch (Exception e) {
                LimeLog.warning("Aday adres yanıt vermedi: " + e.getClass().getSimpleName());
            }
        }
        return null;
    }

    private void startMdns() {
        if (mdns != null || stopped) return;
        MdnsDiscoveryListener listener = new MdnsDiscoveryListener() {
            @Override public void notifyComputerAdded(MdnsComputer pc) {
                if (pc.getLocalAddress() == null) return;
                String a = pc.getLocalAddress().getHostAddress();
                main.post(() -> { if (a != null && !others.contains(a) && others.size() < MAX_ADDRESSES) others.add(a); });
            }
            @Override public void notifyDiscoveryFailure(Exception e) { LimeLog.warning("PC araması başarısız: " + e); }
        };
        try {
            Context app = game.getApplicationContext();
            mdns = Build.VERSION.SDK_INT >= Build.VERSION_CODES.UPSIDE_DOWN_CAKE ? new NsdManagerDiscoveryAgent(app, listener) : new JmDNSDiscoveryAgent(app, listener);
            mdns.startDiscovery(MDNS_QUERY_MS);
        } catch (RuntimeException e) {
            LimeLog.warning("PC araması başlatılamadı: " + e);
        }
    }

    private void stopMdns() {
        if (mdns == null) return;
        try { mdns.stopDiscovery(); } catch (RuntimeException e) { LimeLog.warning("PC araması durdurulamadı: " + e); }
        mdns = null;
    }

    private void show(int text) {
        overlayText.setText(text);
        overlay.setVisibility(View.VISIBLE);
        overlay.bringToFront();
    }
}
