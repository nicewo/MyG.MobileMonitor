package com.limelight.deck;

import android.os.Handler;
import android.os.Looper;

import com.limelight.nvstream.http.LimelightCryptoProvider;

import org.json.JSONException;
import org.json.JSONObject;

import java.net.Socket;
import java.security.KeyStore;
import java.security.Principal;
import java.security.PrivateKey;
import java.security.SecureRandom;
import java.security.cert.Certificate;
import java.security.cert.CertificateException;
import java.security.cert.X509Certificate;
import java.text.SimpleDateFormat;
import java.util.Date;
import java.util.Locale;
import java.util.TimeZone;
import java.util.UUID;
import java.util.concurrent.TimeUnit;

import javax.net.ssl.KeyManager;
import javax.net.ssl.SSLContext;
import javax.net.ssl.SSLEngine;
import javax.net.ssl.SSLPeerUnverifiedException;
import javax.net.ssl.TrustManager;
import javax.net.ssl.X509ExtendedKeyManager;
import javax.net.ssl.X509TrustManager;

import okhttp3.OkHttpClient;
import okhttp3.Request;
import okhttp3.Response;
import okhttp3.WebSocket;
import okhttp3.WebSocketListener;

/**
 * PC'deki DeckApiHost istemcisi. Güven: yalnız eşleştirmede pinlenen PC sertifikası kabul edilir (CA zinciri ya da
 * ad doğrulaması yok); kimlik: uygulamanın eşleştirme istemci sertifikası (karşılıklı TLS). Cihaz kimliği mesajda
 * gönderilmez, PC sertifikadan bulur. Oturum: session.hello → session.ready → profile.get; 30 sn'de bir ping.
 * Bağlantı koparsa artan aralıkla yeniden dener. Geri çağrılar ana iş parçacığında gelir.
 */
public final class DeckClient {
    public static final int PORT = 48020;
    public static final int PROTOCOL_VERSION = 1;
    public static final String DECK_PATH = "/deck/v1", MODE_PATH = "/mode/v1", CHARGE_PATH = "/charge/v1", AUDIO_PATH = "/audio/v1";
    static final String CONNECTING = "Bağlanıyor…";
    private static final long PING_MS = 30_000;
    private static final long[] BACKOFF_MS = {2_000, 5_000, 10_000, 30_000};

    public interface Listener {
        void onStatus(String status, boolean connected);
        void onReady(JSONObject ready);
        void onProfile(JSONObject profile);
        void onError(String code, String message);
        void onTelemetrySnapshot(JSONObject payload);
        void onTelemetryDelta(JSONObject payload);
        void onShortcuts(JSONObject payload);
        default void onClipboard(JSONObject payload) { }
        /** PC komutu yerine getirdi. @param replyTo {@link #command} kimliği */
        default void onCommandDone(String replyTo) { }
        /** PC'de öne gelen programın sayfası; o programın sayfası yoksa null. */
        default void onPageFocus(String pageId) { }
        /** Yalnız mod oturumunda. changing: geçiş başladı; değilse PC'deki gerçek mod. */
        default void onMode(String mode, boolean changing) { }
        /**
         * Mod ve şarj oturumunda. PC şarj ölçümünü istiyor ya da artık istemiyor.
         * @param background PC {@link #CHARGE_PATH} yolunu destekliyor (yalnız mod oturumunda anlamlı)
         */
        default void onChargeSubscribe(boolean enabled, boolean background) { }
        /** Yalnız şarj oturumunda: bağlanılamadı ya da koptu; yeniden denemeye dinleyici karar verir. httpCode bilinmiyorsa 0. */
        default void onDropped(int httpCode) { }
        /**
         * Yalnız mod oturumunda. PC'nin yayın durumu.
         * @param replyTo yanıtlanan {@link #setSession} kimliği; bildirimse null
         */
        default void onSession(JSONObject state, String replyTo) { }
        /**
         * Belli bir isteğe gelen hata.
         * @return işlendi; false ise {@link #onError} çağrılır
         */
        default boolean onReplyError(String replyTo, String message) { return false; }
    }

    private final OkHttpClient http;
    private final String path;
    private String url;
    private final String appVersion;
    private final String screenClass;
    private final boolean once;   // kendiliğinden yeniden bağlanmaz
    private final Listener listener;
    private final Handler main = new Handler(Looper.getMainLooper());
    private WebSocket socket;
    private boolean running;
    private int attempt;

    private final Runnable pinger = new Runnable() {
        @Override public void run() {
            if (socket != null) send("ping", new JSONObject());
            main.postDelayed(this, PING_MS);
        }
    };

    private final Runnable reconnect = this::open;

    public DeckClient(String address, X509Certificate pinnedServerCert, LimelightCryptoProvider crypto,
                      String appVersion, String screenClass, Listener listener, String path) throws Exception {
        this.path = path;
        this.url = urlOf(address, path);
        this.appVersion = appVersion;
        this.screenClass = screenClass;
        this.once = CHARGE_PATH.equals(path);
        this.listener = listener;
        http = newHttp(pinnedServerCert, crypto).build();
    }

    /** Pinli PC sertifikası ve uygulamanın istemci kimliğiyle çalışan istemci; süreleri çağıran değiştirebilir. */
    static OkHttpClient.Builder newHttp(X509Certificate pinnedServerCert, LimelightCryptoProvider crypto) throws Exception {
        X509TrustManager pinned = new X509TrustManager() {
            @Override public void checkClientTrusted(X509Certificate[] chain, String authType) throws CertificateException {
                throw new CertificateException("İstemci doğrulaması yapılmaz");
            }
            @Override public void checkServerTrusted(X509Certificate[] chain, String authType) throws CertificateException {
                if (chain == null || chain.length == 0 || !chain[0].equals(pinnedServerCert))
                    throw new CertificateException("PC sertifikası eşleşmiyor");
            }
            @Override public X509Certificate[] getAcceptedIssuers() { return new X509Certificate[0]; }
        };
        KeyManager identity = new X509ExtendedKeyManager() {
            @Override public String chooseClientAlias(String[] keyType, Principal[] issuers, Socket socket) { return "client"; }
            @Override public String chooseEngineClientAlias(String[] keyType, Principal[] issuers, SSLEngine engine) { return "client"; }
            @Override public X509Certificate[] getCertificateChain(String alias) { return new X509Certificate[]{crypto.getClientCertificate()}; }
            @Override public PrivateKey getPrivateKey(String alias) { return crypto.getClientPrivateKey(); }
            @Override public String[] getClientAliases(String keyType, Principal[] issuers) { return new String[]{"client"}; }
            @Override public String chooseServerAlias(String keyType, Principal[] issuers, Socket socket) { return null; }
            @Override public String[] getServerAliases(String keyType, Principal[] issuers) { return null; }
        };
        SSLContext tls = SSLContext.getInstance("TLS");
        tls.init(new KeyManager[]{identity}, new TrustManager[]{pinned}, new SecureRandom());

        return new OkHttpClient.Builder()
                .sslSocketFactory(tls.getSocketFactory(), pinned)
                // IP adresiyle bağlanılır; ad yerine pinli sertifikanın kendisi doğrulanır
                .hostnameVerifier((hostname, session) -> {
                    try {
                        Certificate[] peer = session.getPeerCertificates();
                        return peer.length > 0 && peer[0].equals(pinnedServerCert);
                    } catch (SSLPeerUnverifiedException e) {
                        return false;
                    }
                })
                .connectTimeout(10, TimeUnit.SECONDS)
                .readTimeout(0, TimeUnit.MILLISECONDS)
                .pingInterval(20, TimeUnit.SECONDS)
                .proxy(java.net.Proxy.NO_PROXY);
    }

    static String urlOf(String address, String path) {
        String host = address.contains(":") && !address.startsWith("[") ? "[" + address + "]" : address;
        return "wss://" + host + ":" + PORT + path;
    }

    /** Aynı PC'ye başka adresten bağlanır; eski (ağı kopmuş olabilen) oturum beklenmeden kesilir. */
    void moveTo(String address) {
        String target = urlOf(address, path);
        if (target.equals(url)) return;
        url = target;
        if (!running) return;
        abort();
        start();
    }

    public void start() {
        if (running) return;
        running = true;
        attempt = 0;
        open();
    }

    public void stop() {
        running = false;
        main.removeCallbacks(pinger);
        main.removeCallbacks(reconnect);
        if (socket != null) {
            send("session.close", object("reason", "İstemci kapattı"));
            socket.close(1000, "Kapatıldı");
            socket = null;
        }
    }

    /** Yanıt vermeyen bağlantıyı beklemeden keser; geri çağrı gelmez. */
    void abort() {
        running = false;
        main.removeCallbacks(pinger);
        main.removeCallbacks(reconnect);
        if (socket != null) socket.cancel();
        socket = null;
    }

    private void open() {
        if (!running) return;
        listener.onStatus(CONNECTING, false);
        socket = http.newWebSocket(new Request.Builder().url(url).build(), new WebSocketListener() {
            @Override public void onOpen(WebSocket ws, Response response) {
                main.post(() -> {
                    if (ws != socket) return;
                    JSONObject hello = new JSONObject();
                    try {
                        hello.put("protocolVersion", PROTOCOL_VERSION);
                        hello.put("appVersion", appVersion);
                        hello.put("screenClass", screenClass);
                    } catch (JSONException ignored) { }
                    send("session.hello", hello);
                });
            }
            @Override public void onMessage(WebSocket ws, String text) {
                main.post(() -> { if (ws == socket) handle(text); });
            }
            @Override public void onClosing(WebSocket ws, int code, String reason) {
                ws.close(1000, null);
            }
            @Override public void onClosed(WebSocket ws, int code, String reason) {
                main.post(() -> dropped(ws, reason == null || reason.isEmpty() ? "Bağlantı kapandı" : reason, 0));
            }
            @Override public void onFailure(WebSocket ws, Throwable t, Response response) {
                String why = response != null && response.code() == 403
                        ? "PC bu cihazı Deck olarak kabul etmedi (PC'de cihazı Deck moduna alın)"
                        : "PC'ye ulaşılamadı";
                int httpCode = response == null ? 0 : response.code();
                main.post(() -> dropped(ws, why, httpCode));
            }
        });
    }

    private void dropped(WebSocket ws, String why, int httpCode) {
        if (ws != socket) return;
        socket = null;
        main.removeCallbacks(pinger);
        if (!running) return;
        if (once) { running = false; listener.onDropped(httpCode); return; }
        long delay = BACKOFF_MS[Math.min(attempt++, BACKOFF_MS.length - 1)];
        listener.onStatus(why + " · " + (delay / 1000) + " sn sonra yeniden denenecek", false);
        main.postDelayed(reconnect, delay);
    }

    private void handle(String text) {
        try {
            JSONObject e = new JSONObject(text);
            JSONObject payload = e.optJSONObject("payload");
            String replyTo = e.isNull("replyTo") ? null : e.optString("replyTo");
            switch (e.optString("type")) {
                case "session.ready":
                    attempt = 0;
                    listener.onStatus("Bağlı", true);
                    listener.onReady(payload);
                    main.removeCallbacks(pinger);
                    main.postDelayed(pinger, PING_MS);
                    send("profile.get", object("profileId", JSONObject.NULL));
                    break;
                case "profile.snapshot":
                case "profile.changed":
                    if (payload != null && payload.optJSONObject("profile") != null) listener.onProfile(payload.getJSONObject("profile"));
                    break;
                case "telemetry.snapshot":
                    if (payload != null) listener.onTelemetrySnapshot(payload);
                    break;
                case "telemetry.delta":
                    if (payload != null) listener.onTelemetryDelta(payload);
                    break;
                case "mode.state":
                case "mode.changing":
                    if (payload == null) break;
                    boolean changing = "mode.changing".equals(e.optString("type"));
                    if (!changing) {
                        attempt = 0;
                        main.removeCallbacks(pinger);
                        main.postDelayed(pinger, PING_MS);
                    }
                    listener.onMode(payload.optString("mode"), changing);
                    break;
                case "charge.subscribe":
                    if (payload == null) break;
                    if (once) {   // şarj oturumunun açıldığını da bu yanıt bildirir
                        main.removeCallbacks(pinger);
                        main.postDelayed(pinger, PING_MS);
                    }
                    listener.onChargeSubscribe(payload.optBoolean("enabled"), payload.optBoolean("background"));
                    break;
                case "page.focus":
                    if (payload != null) listener.onPageFocus(payload.isNull("pageId") ? null : payload.optString("pageId"));
                    break;
                case "clipboard.items":
                    if (payload != null) listener.onClipboard(payload);
                    break;
                case "shortcut.list.result":
                    if (payload != null) listener.onShortcuts(payload);
                    break;
                case "widget.command.result":
                    if (replyTo != null) listener.onCommandDone(replyTo);
                    break;
                case "session.state":
                    if (payload != null) listener.onSession(payload, replyTo);
                    break;
                case "error":
                    if (payload == null || (replyTo != null && listener.onReplyError(replyTo, payload.optString("message")))) break;
                    listener.onError(payload.optString("code"), payload.optString("message"));
                    break;
                default:
                    break;   // pong ve bilinmeyen tipler
            }
        } catch (JSONException | RuntimeException e) {
            // Tek bir mesaj paneli çökertmesin: atlanır, sonraki mesajla devam edilir
            com.limelight.LimeLog.warning("Deck mesajı işlenemedi: " + e);
        }
    }

    /** Görünür widget'ların ölçümlerine abone olur (tam liste; boş liste aboneliği bitirir). */
    public void subscribe(java.util.List<String> metrics) {
        send("telemetry.subscribe", object("metrics", new org.json.JSONArray(metrics)));
    }

    /**
     * Widget'ın düğmesine basıldı. Ne çalışacağına PC, profildeki kayda bakarak karar verir.
     * @return mesaj kimliği; gönderilemediyse null
     */
    public String command(String widgetId, String command, Double value, boolean confirmed) {
        JSONObject p = new JSONObject();
        try {
            p.put("widgetId", widgetId);
            p.put("command", command);
            if (value != null) p.put("value", value.doubleValue());
            p.put("confirmed", confirmed);
        } catch (JSONException ignored) { }
        return send("widget.command", p);
    }

    public void setMode(String mode) { send("mode.set", object("mode", mode)); }

    /**
     * Yayınlanan ekranı ya da sesin yönünü değiştirir; null olan alan değişmez. Yalnız PC session.state gönderdiyse.
     * @return mesaj kimliği; gönderilemediyse null
     */
    public String setSession(String display, String screen, String audio) {
        JSONObject p = new JSONObject();
        try {
            if (display != null) p.put("display", display);
            if (screen != null) p.put("screen", screen);
            if (audio != null) p.put("audio", audio);
        } catch (JSONException ignored) { }
        return send("session.set", p);
    }

    /** Yalnız PC charge.subscribe ile istediyse: eski PC bilinmeyen tipe hata döner, o da mod isteğinin reddi sayılır. */
    public void reportCharge(JSONObject report) { send("charge.report", report); }

    /** Pano widget'ı görünürken PC son kopyalananları gönderir. */
    public void subscribeClipboard(boolean active) { send("clipboard.subscribe", object("active", active)); }

    /** Telefonda düzenlenen paneli kaydeder. PC'de bu arada değiştiyse "conflict" hatası gelir. */
    public void updateProfile(String profileId, long baseRevision, JSONObject content) {
        JSONObject p = new JSONObject();
        try { p.put("profileId", profileId).put("baseRevision", baseRevision).put("content", content); } catch (JSONException ignored) { }
        send("profile.update", p);
    }

    public void requestProfile() { send("profile.get", object("profileId", JSONObject.NULL)); }

    public void requestShortcuts() { send("shortcut.list", new JSONObject()); }

    /** @return mesaj kimliği; gönderilemediyse null */
    private String send(String type, JSONObject payload) {
        if (socket == null) return null;
        try {
            String id = UUID.randomUUID().toString();
            JSONObject e = new JSONObject();
            e.put("version", PROTOCOL_VERSION);
            e.put("messageId", id);
            e.put("type", type);
            e.put("timestampUtc", utcNow());
            e.put("payload", payload);
            return socket.send(e.toString()) ? id : null;
        } catch (JSONException ignored) {
            return null;
        }
    }

    private static JSONObject object(String key, Object value) {
        JSONObject o = new JSONObject();
        try { o.put(key, value); } catch (JSONException ignored) { }
        return o;
    }

    private static String utcNow() {
        SimpleDateFormat f = new SimpleDateFormat("yyyy-MM-dd'T'HH:mm:ss.SSS'Z'", Locale.US);
        f.setTimeZone(TimeZone.getTimeZone("UTC"));
        return f.format(new Date());
    }

    /** Ekran sınıfı: en kısa kenar >= 600dp tablet; değilse yönlendirmeye göre telefon dikey/yatay. */
    public static String screenClassOf(android.content.res.Configuration c) {
        if (c.smallestScreenWidthDp >= 600) return "tablet";
        return c.orientation == android.content.res.Configuration.ORIENTATION_LANDSCAPE ? "phoneLandscape" : "phonePortrait";
    }
}
