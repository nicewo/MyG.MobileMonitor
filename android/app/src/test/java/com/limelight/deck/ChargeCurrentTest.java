package com.limelight.deck;

import static org.junit.Assert.*;

import org.junit.Test;

/** Ham akımın birim ve işaret kuralı (MyG.PowerAnalyzer AkimCozucu ile aynı). */
public class ChargeCurrentTest {
    private final ChargeCurrent c = new ChargeCurrent(0, null);

    private void repeat(int n, long raw) { for (int i = 0; i < n; i++) c.toMa(raw, false, false); }
    private static void ma(int expected, Integer actual) { assertEquals(Integer.valueOf(expected), actual); }

    @Test public void largeValuesAreMicroAmps() { ma(3189, c.toMa(3_189_100, true, true)); }
    @Test public void smallValuesAreMilliAmps() { ma(1500, c.toMa(1500, true, true)); }

    @Test public void unitBoundary() {
        ma(19_999, new ChargeCurrent(0, null).toMa(19_999, true, true));
        ma(20, new ChargeCurrent(0, null).toMa(20_000, true, true));
    }

    @Test public void unitStaysMicroAfterLargeValue() {
        c.toMa(-400_000, false, false);
        ma(5, c.toMa(5_000, true, true));
        ma(5, new ChargeCurrent(400_000, null).toMa(5_000, true, true));   // saklanan birim
    }

    @Test public void missingValuesGiveNoReport() {
        assertNull(c.toMa(Integer.MIN_VALUE, true, true));
        assertNull(c.toMa(Long.MIN_VALUE, true, true));
        assertNull(c.toMa(0, true, true));
        assertEquals(0, c.largest());
        c.toMa(500_000, true, true);
        ma(0, c.toMa(0, true, false));   // ölçüm destekleniyorsa 0 geçerli
    }

    @Test public void unlearnedNegativeIsFlippedOnlyWhileCharging() {
        ma(2000, c.toMa(-2_000_000, true, true));
        ma(-300, c.toMa(-300_000, true, false));
        assertNull(c.inverted());
    }

    @Test public void invertedSignIsLearnedAfterTenSamples() {
        repeat(9, 400_000);
        assertNull(c.inverted());
        ma(-400, c.toMa(400_000, false, false));
        assertEquals(Boolean.TRUE, c.inverted());
        ma(2000, c.toMa(-2_000_000, true, true));
        ma(-300, c.toMa(300_000, true, true));   // takılı ama yetmiyor
    }

    @Test public void lateReadingsAfterUnplugDoNotMislead() {
        repeat(4, 3_000_000);
        repeat(10, -400_000);
        assertEquals(Boolean.FALSE, c.inverted());
        ma(-300, c.toMa(-300_000, true, true));
    }

    @Test public void pluggingInRestartsLearning() {
        repeat(9, 400_000);
        c.toMa(400_000, true, true);
        repeat(9, 400_000);
        assertNull(c.inverted());
    }
}
