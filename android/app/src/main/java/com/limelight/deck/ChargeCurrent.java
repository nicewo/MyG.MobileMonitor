package com.limelight.deck;

/**
 * Ham batarya akımını mA'e çevirir (+ bataryaya giriyor, - çıkıyor). Üreticiler farklı birim (µA / mA) ve işaret
 * kullanır; ikisi de ölçümden öğrenilir. Kural MyG.PowerAnalyzer'daki AkimCozucu ile aynıdır. Android'den bağımsızdır.
 *
 * <p>Yön iki kesin durumdan öğrenilir (+1 / -1, 0: henüz bilinmiyor). {@link #chargeSign}: güçlü şarjda akım bataryaya
 * giriyordur, cihaz tek başına bu kadar çekemez. {@link #idleSign}: fişsizken akım bataryadan çıkıyordur. İkisi aynıysa
 * cihaz yön vermiyordur ve yön şarj durumundan alınır. Zayıf USB şarjı kanıt sayılmaz; akım iki yöne de akabilir.
 */
final class ChargeCurrent {
    /** Çalışan bir cihaz 20 mA'den fazla çeker; bu değere hiç ulaşmayan ham ölçüm µA olamaz. */
    static final long MICRO_FROM = 20_000;
    private static final int NOISE_MA = 20, STRONG_MA = 1500, STRONG_SAMPLES = 5, UNPLUGGED_SKIP = 20, IDLE_SAMPLES = 10;

    private long largest;
    private int chargeSign, idleSign;
    private int unplugged, idleRun, chargeRun;

    ChargeCurrent(long largest, int chargeSign, int idleSign) {
        this.largest = largest;
        this.chargeSign = chargeSign;
        this.idleSign = idleSign;
    }

    long largest() { return largest; }
    int chargeSign() { return chargeSign; }
    int idleSign() { return idleSign; }

    /** @return mA; cihaz akımı vermiyorsa null */
    Integer toMa(long raw, boolean plugged, boolean charging) {
        if (raw == Integer.MIN_VALUE || raw == Long.MIN_VALUE) return null;
        largest = Math.max(largest, Math.abs(raw));
        if (largest == 0) return null;   // şimdiye dek hep 0: ölçüm desteklenmiyor
        return (int) Math.round(solve(largest < MICRO_FROM ? raw : raw / 1000.0, plugged, charging));
    }

    private double solve(double ma, boolean plugged, boolean charging) {
        double size = Math.abs(ma);
        if (!plugged) {
            chargeRun = 0;
            // Sensör fiş çekildikten sonra bir süre eski şarj akımını verebilir: ilk ölçümler kanıt sayılmaz
            if (++unplugged > UNPLUGGED_SKIP && size > NOISE_MA) {
                idleRun = count(idleRun, ma);
                if (Math.abs(idleRun) >= IDLE_SAMPLES) idleSign = idleRun > 0 ? 1 : -1;
            }
            return -size;   // fişsiz cihaz şarj olamaz
        }
        unplugged = idleRun = 0;
        if (charging && size >= STRONG_MA) {
            chargeRun = count(chargeRun, ma);
            if (Math.abs(chargeRun) >= STRONG_SAMPLES) chargeSign = chargeRun > 0 ? 1 : -1;
        } else {
            chargeRun = 0;
        }
        boolean signless = chargeSign != 0 && chargeSign == idleSign;
        // Yön bilinmiyor ya da yalnız fişsizden tahmin ediliyorsa şarj durumuna güvenilir
        if (charging && (signless || chargeSign == 0)) return size;
        if (signless) return -size;
        int sign = chargeSign != 0 ? chargeSign : -idleSign;
        return sign == 0 ? ma : ma * sign;
    }

    /** Aynı işaret art arda kaç kez geldi (+/-). */
    private static int count(int run, double ma) { return ma > 0 ? Math.max(run, 0) + 1 : Math.min(run, 0) - 1; }
}
