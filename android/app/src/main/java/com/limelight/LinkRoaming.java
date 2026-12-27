package com.limelight;

import com.limelight.nvstream.jni.MoonBridge;

import java.util.ArrayDeque;
import java.util.ArrayList;
import java.util.Collection;
import java.util.LinkedHashSet;
import java.util.List;

/**
 * Yayının kablo ile Wi-Fi arasında geçiş kararları (belge 7.3). Android'den bağımsızdır; süreler çağırandan gelir (ms, artan saat).
 * {@link #state()} dışındaki çağrılar tek iş parçacığındadır.
 */
final class LinkRoaming {
    enum State {
        /** İlk bağlantı daha kurulmadı: hatalar eskisi gibi gösterilir. */
        IDLE,
        STREAMING, RECONNECTING,
        /** Kablo takılırken yayın ekranının üstüne başka ekran geldi; dönünce sürer. */
        SUSPENDED,
        /** Süre doldu; kullanıcı yeniden deneyebilir. */
        FAILED,
        /** Kullanıcı kesti ya da ekran kapandı: bir daha bağlanılmaz. */
        ENDED
    }

    static final long LIMIT_MS = 30_000;
    /** İlk deneme hemen, sonrakiler bu aralıklarla. */
    private static final long[] RETRY_MS = {0, 500, 1_000, 2_000, 3_000};
    /** Bundan kısa süren bağlantı kopmayı bitirmiş sayılmaz: süre ve aralıklar kaldığı yerden sürer. */
    private static final long SETTLED_MS = 10_000;
    private static final long CABLE_STABLE_MS = 5_000;
    private static final long SWITCH_WINDOW_MS = 60_000, HOLD_MS = 300_000;
    private static final int MAX_SWITCHES = 2;
    private static final long PLUG_WINDOW_MS = 60_000;
    private static final long NEVER = -1;

    private final boolean returnToCable;
    private final ArrayDeque<Long> switches = new ArrayDeque<>();
    private volatile State state = State.IDLE;
    private volatile boolean reconnectedOnce;
    private boolean onCable, returning;
    private long lostAt = NEVER, connectedAt = NEVER, cableSince = NEVER, holdUntil = NEVER, pluggedAt = NEVER;
    private int attempts;

    /** @param returnToCable "Kablo takılınca kabloya geç" ayarı */
    LinkRoaming(boolean returnToCable) { this.returnToCable = returnToCable; }

    State state() { return state; }
    boolean isOnCable() { return onCable; }

    void onConnected(boolean cable, long now) {
        if (state == State.ENDED) return;
        if (state != State.IDLE) {
            reconnectedOnce = true;
            if (cable != onCable) switches.add(now);
        }
        if (returning && !cable) holdUntil = now + HOLD_MS;   // kablo ağı var ama yayın kurulamadı: aynı şey tekrarlanmasın
        returning = false;
        onCable = cable;
        connectedAt = now;
        cableSince = NEVER;
        state = State.STREAMING;
    }

    /** Yayının ağı gitti. @return yeniden bağlanma başladı */
    boolean onLost(long now) {
        if (state != State.STREAMING) return false;
        if (lostAt == NEVER || now - connectedAt >= SETTLED_MS) restart(now);
        state = State.RECONNECTING;
        return true;
    }

    /** Kopma kodu ağ kaynaklı mı; PC'nin bitirdiği yayına ve kod çözme hatalarına yeniden bağlanılmaz. Her iş parçacığından çağrılabilir. */
    boolean handles(int errorCode) {
        State s = state;
        if (s != State.STREAMING && s != State.RECONNECTING) return false;
        switch (errorCode) {
            case MoonBridge.ML_ERROR_GRACEFUL_TERMINATION:
            case MoonBridge.ML_ERROR_UNEXPECTED_EARLY_TERMINATION:
            case MoonBridge.ML_ERROR_PROTECTED_CONTENT:
            case MoonBridge.ML_ERROR_FRAME_CONVERSION:
                return false;
            case MoonBridge.ML_ERROR_NO_VIDEO_TRAFFIC:
            case MoonBridge.ML_ERROR_NO_VIDEO_FRAME:
                return reconnectedOnce;   // ilk bağlantıda güvenlik duvarı uyarısı gösterilmeli
            default:
                return true;
        }
    }

    /** Sonraki denemeye kalan süre; süre dolduysa -1 ve {@link State#FAILED}. */
    long nextDelay(long now) {
        long delay = RETRY_MS[Math.min(attempts++, RETRY_MS.length - 1)];
        if (now - lostAt + delay < LIMIT_MS) return delay;
        state = State.FAILED;
        return -1;
    }

    /** Süren denemenin en geç bitmesi gereken süre. */
    long remaining(long now) { return Math.max(0, LIMIT_MS - (now - lostAt)); }

    /** "Yeniden bağlan" düğmesi. */
    boolean retry(long now) {
        if (state != State.FAILED) return false;
        restart(now);
        state = State.RECONNECTING;
        return true;
    }

    void stop() { state = State.ENDED; }

    // ---- Kabloya dönüş ----

    /** Düzenli çağrılır. @param cableReady PC'nin adresi USB ağında. @return kabloya geçilsin */
    boolean shouldReturnToCable(boolean cableReady, long now) {
        if (!returnToCable || state != State.STREAMING || onCable || !cableReady) {
            cableSince = NEVER;
            return false;
        }
        if (cableSince == NEVER) cableSince = now;
        if (now - cableSince < CABLE_STABLE_MS || now < holdUntil) return false;
        while (!switches.isEmpty() && now - switches.peek() >= SWITCH_WINDOW_MS) switches.remove();
        if (switches.size() >= MAX_SWITCHES) {   // gevşek kablo: bu geçiş sınırı aşardı
            holdUntil = now + HOLD_MS;
            return false;
        }
        return true;
    }

    /** Kablodaki PC yanıt vermedi: 5 sn yeniden sayılır. */
    void cableNotReady() { cableSince = NEVER; }

    boolean beginReturn(long now) {
        if (state != State.STREAMING || onCable) return false;
        restart(now);
        returning = true;
        state = State.RECONNECTING;
        return true;
    }

    // ---- Kablo takılırken üstüne ekran gelmesi ----

    void onUsb(boolean plugged, long now) { pluggedAt = plugged ? now : NEVER; }

    /** Ekran arkada kalıyor. @return true: yeni takılan kablo yüzünden olabilir, yayın ekranı kapatılmaz */
    boolean suspend(long now) {
        if (state == State.SUSPENDED) return true;
        boolean live = (state == State.STREAMING && !onCable) || state == State.RECONNECTING;
        if (!live || !returnToCable || pluggedAt == NEVER || now - pluggedAt >= PLUG_WINDOW_MS) return false;
        state = State.SUSPENDED;
        return true;
    }

    boolean resume(long now) {
        if (state != State.SUSPENDED) return false;
        restart(now);
        state = State.RECONNECTING;
        return true;
    }

    private void restart(long now) {
        lostAt = now;
        attempts = 0;
        returning = false;
    }

    // ---- Adres ve bit hızı ----

    /**
     * Denenecek adresler, sırayla ve yinelenmeden. Kablo ağındaki adres sona kalır: o ağ varken de Wi-Fi'ye geçiliyorsa kablo güvenilmezdir.
     * @param current   kopan yayının adresi; kablodaydıysa null
     * @param cable     şu an USB ağında olan adresler
     */
    static List<String> candidates(String current, List<String> reported, List<String> others, Collection<String> cable) {
        LinkedHashSet<String> all = new LinkedHashSet<>();
        all.add(current);
        all.addAll(reported);
        all.addAll(others);
        all.remove(null);
        all.remove("");
        List<String> order = new ArrayList<>(), last = new ArrayList<>();
        for (String a : all) (cable.contains(a) ? last : order).add(a);
        order.addAll(last);
        return order;
    }

    /** @param wifiMax PC'nin Wi-Fi tavanı (Kbps); bilinmiyorsa 0. Kablo değeri Wi-Fi'ye taşınmaz. */
    static int bitrate(boolean cable, boolean metered, int normal, int meteredBitrate, int wifiMax) {
        if (cable) return normal;
        int b = metered ? meteredBitrate : normal;
        return wifiMax > 0 ? Math.min(b, wifiMax) : b;
    }
}
