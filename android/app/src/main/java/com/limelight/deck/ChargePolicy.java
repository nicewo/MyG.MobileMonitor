package com.limelight.deck;

/** Arka plan şarj bağlantısının kararları (belge 7.1). Android'den bağımsızdır. */
final class ChargePolicy {
    static final long SCREEN_ON_MS = 5_000, SCREEN_OFF_MS = 15_000;
    private static final long[] RETRY_MS = {5_000, 15_000, 60_000, 300_000};

    enum Subscription { SAVE, PAUSE, FORGET, IGNORE }

    private ChargePolicy() { }

    /**
     * @param pausedByPc PC son abonelikte istemediğini bildirdi
     * @param appOpened  uygulama yeni öne geldi: PC'nin isteği yeniden sorulur
     */
    static boolean shouldRun(boolean settingOn, boolean hasPc, boolean pausedByPc, boolean appOpened) {
        return settingOn && hasPc && (!pausedByPc || appOpened);
    }

    /** Rapor aralığı; 0: rapor yok ve oturum kapalı (ekran kapalı, fişsiz). */
    static long reportPeriod(boolean screenOn, boolean plugged) {
        return screenOn ? SCREEN_ON_MS : plugged ? SCREEN_OFF_MS : 0;
    }

    /** Mod oturumu rapor verirken arka plan oturumu susar. */
    static boolean serviceReports(boolean subscribed, boolean modeLinkReports, long period) {
        return subscribed && !modeLinkReports && period > 0;
    }

    /** @param failures bu beklemeden önce art arda kaç bekleme oldu */
    static long retryDelay(int failures) { return RETRY_MS[Math.max(0, Math.min(failures, RETRY_MS.length - 1))]; }

    /** İşlemci yalnız ekran kapalı ve fişteyken uyanık tutulur. */
    static boolean needsWakeLock(boolean screenOn, boolean plugged) { return !screenOn && plugged; }

    /**
     * Mod oturumundan gelen abonelik saklanan PC'yi nasıl etkiler.
     * @param background PC /charge/v1 yolunu destekliyor
     * @param samePc     saklanan PC bu
     */
    static Subscription onModeSubscribe(boolean enabled, boolean background, boolean samePc) {
        if (background && enabled) return Subscription.SAVE;
        if (!samePc) return Subscription.IGNORE;
        return background ? Subscription.PAUSE : Subscription.FORGET;   // desteklemiyor: PC eski sürüme dönmüş
    }
}
