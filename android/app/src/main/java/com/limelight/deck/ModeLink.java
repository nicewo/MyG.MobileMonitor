package com.limelight.deck;

import android.app.Activity;
import android.content.Context;

import com.limelight.nvstream.http.LimelightCryptoProvider;

import org.json.JSONObject;

import java.lang.ref.WeakReference;
import java.security.cert.X509Certificate;
import java.util.HashSet;
import java.util.Set;

/**
 * Kullanım modunu (Ek monitör / Deck) PC ile iki yönde eşitler. Bağlantı ekranı ({@link com.limelight.AppView}) sahibidir;
 * üstünde yayın ya da Deck paneli açıkken de bağlı kalır. PC tarafı desteklemiyorsa (eski sürüm) mod bilinmez ve ekran
 * eskisi gibi yalnız PC'nin verdiği izne bakar. Tüm çağrılar ana iş parçacığındadır.
 */
public final class ModeLink implements DeckClient.Listener {
    public static final String MONITOR = "monitor", DECK = "deck";

    public interface Listener {
        /** @param open yeni moda ait ekran kendiliğinden açılmalı mı */
        void onModeChanged(String mode, boolean open);
        void onModeSwitching(String target);
        void onModeError(String message);
        /** PC'ye bağlanıldı ya da yeniden bağlanıldı. */
        default void onLinked() { }
        /** PC şarj ölçümünü istedi ya da bıraktı. background: PC arka plan oturumunu da destekliyor. */
        default void onChargeSubscribe(boolean enabled, boolean background) { }
    }

    /** Yayın ekranı: PC'nin yayın durumu ve {@link #setSession} sonuçları. */
    public interface SessionListener {
        /**
         * @param state   PC'deki gerçek durum; bağlantı yokken null
         * @param replyTo yanıtlanan isteğin kimliği; bildirimse null
         */
        void onSession(SessionState state, String replyTo);
        void onSessionError(String replyTo, String message);
    }

    private static ModeLink current;
    private static SessionListener sessionListener;
    private static WeakReference<Activity> screen = new WeakReference<>(null);
    private static volatile boolean leavingMonitor;

    private final Listener listener;
    private DeckClient client;
    private ChargeReporter charge;
    private boolean connected, openAfter, closedScreen, inTransition;
    private String mode, requested;
    private SessionState session;
    private final Set<String> sessionRequests = new HashSet<>();   // bunların hatası mod isteğinin reddi sayılmaz

    public ModeLink(Listener listener) { this.listener = listener; }

    public void start(Context context, String address, X509Certificate cert, LimelightCryptoProvider crypto, String appVersion) throws Exception {
        client = new DeckClient(address, cert, crypto, appVersion, "tablet", this, DeckClient.MODE_PATH);
        charge = new ChargeReporter(context, client::reportCharge);
        current = this;
        client.start();
    }

    public void stop() {
        if (charge != null) charge.stop();
        charge = null;
        if (client != null) client.stop();
        client = null;
        connected = false;
        dropSession();
        if (current == this) current = null;
        ChargeLinkService.modeLinkChanged();
    }

    /** Uygulama arka plana geçti: oturum kapanır, {@link #resume()} ile yeniden açılır. */
    static void suspend() {
        ModeLink l = current;
        if (l == null || l.client == null) return;
        l.client.stop();
        l.onStatus("", false);
    }

    static void resume() { if (current != null && current.client != null) current.client.start(); }

    /** Yayın başka ağa geçti: mod oturumu da PC'nin o ağdaki adresine taşınır. */
    public static void moveTo(String address) { if (current != null && current.client != null) current.client.moveTo(address); }

    /** Şarj raporu şu an mod oturumundan mı gidiyor. */
    static boolean isReporting() { return current != null && current.charge != null && current.charge.isRunning(); }

    /** PC'deki mod; bağlı değilken ya da PC desteklemiyorken null. */
    public String mode() { return connected ? mode : null; }

    /** @param open geçiş bitince o modun ekranı açılsın mı */
    public void request(String target, boolean open) {
        if (!connected) return;
        requested = target;
        openAfter = open;
        inTransition = true;
        if (client != null) client.setMode(target);
        listener.onModeSwitching(target);
    }

    // ---- Yayın ve Deck ekranları ----

    /** Yayın ya da Deck ekranı açıldı; mod değişince bu ekran kapatılır. */
    public static void attach(Activity a) { screen = new WeakReference<>(a); }
    public static boolean hasScreen() { return alive(screen.get()); }
    private static boolean alive(Activity a) { return a != null && !a.isFinishing() && !a.isDestroyed(); }

    public static boolean available() { return current != null && current.connected && current.mode != null; }
    public static void switchTo(String target) { if (current != null) current.request(target, true); }

    /** Yayın mod değişimi yüzünden kapanıyor: "bağlantı koptu" uyarısı gösterilmez. */
    public static boolean isLeavingMonitor() { return leavingMonitor; }
    public static void monitorStarted(Activity a) { leavingMonitor = false; PcAudioService.stopForMonitor(); attach(a); }

    // ---- Yayının ekranı ve sesi ----

    public static void setSessionListener(SessionListener l) { sessionListener = l; }
    /** Yeni yayın ekranı kendini kaydettiyse ona dokunulmaz. */
    public static void clearSessionListener(SessionListener l) { if (sessionListener == l) sessionListener = null; }

    /** PC'nin bildirdiği yayın durumu; bağlı değilken ya da PC eski sürümken null. */
    public static SessionState session() { return current == null ? null : current.session; }

    /**
     * Ekranı ya da sesi değiştirmesini PC'den ister; null olan alan değişmez.
     * @return isteğin kimliği; gönderilemediyse null
     */
    public static String setSession(String display, String screen, String audio) {
        if (session() == null || current.client == null) return null;
        String id = current.client.setSession(display, screen, audio);
        if (id != null) current.sessionRequests.add(id);
        return id;
    }

    private void dropSession() {
        sessionRequests.clear();
        if (session == null) return;
        session = null;
        if (sessionListener != null) sessionListener.onSession(null, null);
    }

    private void closeScreen() {
        Activity a = screen.get();
        if (!alive(a)) return;
        closedScreen = true;
        a.finish();
    }

    // ---- PC'den gelenler ----

    @Override public void onStatus(String status, boolean nowConnected) {
        if (nowConnected) return;   // mod bilgisi gelince bağlı sayılır
        if (charge != null) charge.stop();   // abonelik oturumla biter; yeniden bağlanınca PC tekrar ister
        boolean was = connected;
        connected = false;
        dropSession();
        requested = null;
        inTransition = false;
        ChargeLinkService.modeLinkChanged();
        if (was) listener.onModeChanged(null, false);
    }

    @Override public void onMode(String target, boolean changing) {
        if (changing) {
            inTransition = true;
            if (DECK.equals(target)) { leavingMonitor = true; closeScreen(); }
            listener.onModeSwitching(target);
            return;
        }
        String before = mode;
        boolean linked = !connected;
        connected = true;
        mode = target;
        if (linked) listener.onLinked();
        boolean own = target.equals(requested), changed = before != null && !before.equals(target);
        if (before != null && !changed && !inTransition) return;             // bilinen modun tekrarı
        if (before != null && !changed && requested != null && !own) return;   // istek sürerken gelen eski durum; sonucu yanıt belirler
        inTransition = false;
        boolean open = changed ? !own || openAfter : closedScreen;   // geçiş olmadıysa kapattığımız ekranı geri aç
        requested = null;
        if (MONITOR.equals(target)) { leavingMonitor = false; PcAudioService.stopForMonitor(); }
        if (changed) closeScreen();
        closedScreen = false;
        listener.onModeChanged(target, open);
    }

    @Override public void onError(String code, String message) {
        if (requested == null) return;
        requested = null;
        inTransition = false;
        leavingMonitor = false;
        boolean reopen = closedScreen;
        closedScreen = false;
        listener.onModeError(message);
        listener.onModeChanged(mode, reopen);
    }

    @Override public void onChargeSubscribe(boolean enabled, boolean background) {
        if (charge == null) return;
        if (enabled && connected) charge.start(); else charge.stop();
        ChargeLinkService.modeLinkChanged();
        listener.onChargeSubscribe(enabled, background);
    }

    @Override public void onSession(JSONObject state, String replyTo) {
        session = SessionState.parse(state);
        sessionRequests.remove(replyTo);
        if (sessionListener != null) sessionListener.onSession(session, replyTo);
    }

    @Override public boolean onReplyError(String replyTo, String message) {
        if (!sessionRequests.remove(replyTo)) return false;
        if (sessionListener != null) sessionListener.onSessionError(replyTo, message);
        return true;
    }

    @Override public void onReady(JSONObject ready) { }
    @Override public void onProfile(JSONObject profile) { }
    @Override public void onTelemetrySnapshot(JSONObject payload) { }
    @Override public void onTelemetryDelta(JSONObject payload) { }
    @Override public void onShortcuts(JSONObject payload) { }
}
