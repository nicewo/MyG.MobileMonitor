package com.limelight.deck;

/**
 * Ham batarya akımını mA'e çevirir (+ bataryaya giriyor, - çıkıyor). Üreticiler farklı birim (µA / mA) ve işaret
 * kullanır; ikisi de ölçümden öğrenilir. Kural MyG.PowerAnalyzer'daki AkimCozucu ile aynıdır. Android'den bağımsızdır.
 */
final class ChargeCurrent {
    /** Çalışan bir cihaz 20 mA'den fazla çeker; bu değere hiç ulaşmayan ham ölçüm µA olamaz. */
    static final long MICRO_FROM = 20_000;
    private static final int LEARN_SAMPLES = 10, NOISE_MA = 20;

    private long largest;
    private Boolean inverted;   // null: işaret henüz öğrenilmedi
    private int positive, negative;

    ChargeCurrent(long largest, Boolean inverted) {
        this.largest = largest;
        this.inverted = inverted;
    }

    long largest() { return largest; }
    Boolean inverted() { return inverted; }

    /** @return mA; cihaz akımı vermiyorsa null */
    Integer toMa(long raw, boolean plugged, boolean charging) {
        if (raw == Integer.MIN_VALUE || raw == Long.MIN_VALUE) return null;
        largest = Math.max(largest, Math.abs(raw));
        if (largest == 0) return null;   // şimdiye dek hep 0: ölçüm desteklenmiyor
        double ma = largest < MICRO_FROM ? raw : raw / 1000.0;
        if (plugged) {
            positive = negative = 0;
        } else {
            // Fiş çekilince değer birkaç saniye gecikebilir: art arda aynı işaret beklenir
            if (ma > NOISE_MA) { positive++; negative = 0; }
            else if (ma < -NOISE_MA) { negative++; positive = 0; }
            if (positive >= LEARN_SAMPLES) inverted = true;
            if (negative >= LEARN_SAMPLES) inverted = false;
        }
        boolean flip = inverted != null ? inverted : charging && ma < 0;
        return (int) Math.round(flip ? -ma : ma);
    }
}
