package com.limelight.deck;

import java.util.Objects;

/**
 * PC'deki programa göre sayfa kararı (saf sınıf, zaman dışarıdan verilir, ms). Kısa süreli pencereler (Alt+Tab, masaüstü)
 * program değişikliği sayılmaz; otomatik geçiş ancak program yeterince önde kalınca ve kullanıcı ekranla uğraşmazken olur.
 */
final class DeckPageFollow {
    static final String OFF = "off", SUGGEST = "suggest", AUTO = "auto";
    static final long SETTLE_MS = 3_000, DWELL_MS = 8_000, TOUCH_QUIET_MS = 15_000;

    private String raw, program;          // son bildirilen sayfa; geçerli sayılan program sayfası
    private long rawSince, programSince;
    private boolean pending;              // program değişti, henüz geçilmedi
    private boolean hasDismissed;         // kullanıcı, henüz geçerli sayılmamış bir programdayken elle sayfa seçti
    private String dismissed;
    private boolean down;
    private long lastTouch = -TOUCH_QUIET_MS;

    void reset() {
        raw = program = dismissed = null;
        pending = hasDismissed = false;
    }

    void focus(String pageId, long now) {
        settle(now);
        if (Objects.equals(pageId, raw)) return;
        raw = pageId;
        rawSince = now;
        if (Objects.equals(raw, program)) hasDismissed = false;
    }

    /** @return geçerli program sayfası; programın sayfası yoksa null */
    String program(long now) {
        settle(now);
        return program;
    }

    /** Kullanıcı sayfayı elle değiştirdi: öndeki program değişene kadar dokunulmaz. */
    void manual(long now) {
        settle(now);
        pending = false;
        hasDismissed = !Objects.equals(raw, program);
        dismissed = raw;
    }

    void touch(boolean fingerDown, long now) {
        down = fingerDown;
        lastTouch = now;
    }

    /**
     * @param blocked düzenleme modu ya da açık pencere
     * @return otomatik geçiş şimdi yapılmalıysa true (bir kez); hedef {@link #program}
     */
    boolean due(long now, boolean blocked) {
        settle(now);
        if (!pending || blocked || down || !Objects.equals(raw, program)) return false;
        if (now - programSince < DWELL_MS || now - lastTouch < TOUCH_QUIET_MS) return false;
        pending = false;
        return true;
    }

    private void settle(long now) {
        if (Objects.equals(raw, program) || now - rawSince < SETTLE_MS) return;
        program = raw;
        programSince = rawSince;
        pending = !(hasDismissed && Objects.equals(dismissed, program));
        hasDismissed = false;
    }
}
