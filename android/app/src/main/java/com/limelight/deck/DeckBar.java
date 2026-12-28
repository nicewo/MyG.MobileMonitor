package com.limelight.deck;

/**
 * Deck üst çubuğunun görünürlüğü ve dokunma kararı (saf sınıf; zaman ms, uzaklıklar dp olarak dışarıdan verilir).
 * Çubuk karoların üstüne iner; sabitken ya da düzenlerken kendi yerini ayırır ve kapanmaz.
 */
final class DeckBar {
    static final String HIDE = "hide", PINNED = "pinned";
    static final long INTRO_MS = 3_000, IDLE_MS = 4_000, AFTER_PICK_MS = 1_000, MENU_IDLE_MS = 10_000;
    static final float PULL_DP = 16, TAP_DP = 24;

    /** Parmağın indiği yer. HANDLE: göstergenin dokunma alanı, EDGE: ekranın üst kenarı. */
    enum Area { HANDLE, EDGE, BAR, MENU, OTHER }
    private enum Gesture { NONE, SWALLOWED, HANDLE, EDGE, HOLD }

    private boolean pinned, editing, open, menu;
    private long hideAt;
    private Gesture gesture = Gesture.NONE;

    boolean fixed() { return pinned || editing; }
    boolean visible() { return fixed() || open; }
    boolean menuOpen() { return menu; }

    void setPinned(boolean on) { pinned = on; open = menu = false; }
    void setEditing(boolean on) { editing = on; open = menu = false; }

    void show(long now, long forMs) {
        open = true;
        hideAt = now + forMs;
    }

    void openMenu(long now) {
        menu = true;
        show(now, MENU_IDLE_MS);
    }

    /** Menüden seçim yapıldı. */
    void close() { open = menu = false; }

    /** Sayfa seçildi: çubuk kısa süre sonra kapanır. Kapalıysa açılmaz. */
    void picked(long now) { if (open) hideAt = now + AFTER_PICK_MS; }

    void tick(long now) { if (gesture != Gesture.HOLD && now >= hideAt) close(); }

    /** @return geri tuşu çubuk ya da menü için kullanıldıysa true */
    boolean back() {
        if (menu && fixed()) { menu = false; return true; }
        if (fixed() || !open) return false;
        close();
        return true;
    }

    /** @param waking ekran karartmasından uyandıran dokunuş: hiçbir şeyi açmaz, kapatmaz */
    void down(Area area, boolean waking) {
        if (waking) { gesture = Gesture.SWALLOWED; return; }
        if (menu) {
            if (area == Area.MENU) { gesture = Gesture.HOLD; return; }
            menu = false;
            if (area != Area.BAR) open = false;
            gesture = Gesture.SWALLOWED;
        } else if (visible()) {
            if (area == Area.BAR) gesture = Gesture.HOLD;
            else if (fixed()) gesture = Gesture.NONE;
            else { open = false; gesture = Gesture.SWALLOWED; }
        } else gesture = area == Area.HANDLE ? Gesture.HANDLE : area == Area.EDGE ? Gesture.EDGE : Gesture.NONE;
    }

    /** @return aşağı çekme çubuğu şimdi açtıysa true (bir kez); karoya giden dokunuş iptal edilmelidir */
    boolean move(float dx, float dy, long now) {
        if (gesture != Gesture.HANDLE && gesture != Gesture.EDGE || dy < PULL_DP || dy <= Math.abs(dx)) return false;
        gesture = Gesture.SWALLOWED;
        show(now, IDLE_MS);
        return true;
    }

    void up(float dx, float dy, long now) {
        if (gesture == Gesture.HANDLE) {
            if (Math.abs(dx) < TAP_DP && Math.abs(dy) < TAP_DP) show(now, IDLE_MS);
            gesture = Gesture.SWALLOWED;
        } else release(now);
    }

    void cancel(long now) {
        if (gesture == Gesture.HANDLE) gesture = Gesture.SWALLOWED; else release(now);
    }

    private void release(long now) {
        if (gesture == Gesture.HOLD) hideAt = now + (menu ? MENU_IDLE_MS : IDLE_MS);
        if (gesture != Gesture.SWALLOWED) gesture = Gesture.NONE;
    }

    /** Süren dokunuş karolara gitmemeli. */
    boolean swallows() { return gesture == Gesture.SWALLOWED || gesture == Gesture.HANDLE; }
}
