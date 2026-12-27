package com.limelight.deck;

import static org.junit.Assert.*;

import org.junit.Test;

/** Ham akımın birim ve yön kuralı. Yön testleri MyG.PowerAnalyzer AnalizTest'ten taşındı. */
public class ChargeCurrentTest {
    private final ChargeCurrent c = new ChargeCurrent(0, 0, 0);

    private void unplugged(int n, long raw) { for (int i = 0; i < n; i++) assertTrue(c.toMa(raw, false, false) < 0); }
    private void charging(int n, long raw) { for (int i = 0; i < n; i++) c.toMa(raw, true, true); }
    private static void ma(int expected, Integer actual) { assertEquals(Integer.valueOf(expected), actual); }

    // ---- Birim ----

    @Test public void largeValuesAreMicroAmps() { ma(3189, c.toMa(3_189_100, true, true)); }
    @Test public void smallValuesAreMilliAmps() { ma(1500, c.toMa(1500, true, true)); }

    @Test public void unitBoundary() {
        ma(19_999, new ChargeCurrent(0, 0, 0).toMa(19_999, true, true));
        ma(20, new ChargeCurrent(0, 0, 0).toMa(20_000, true, true));
    }

    @Test public void unitStaysMicroAfterLargeValue() {
        c.toMa(-400_000, false, false);
        ma(5, c.toMa(5_000, true, true));
        ma(5, new ChargeCurrent(400_000, 0, 0).toMa(5_000, true, true));   // saklanan birim
    }

    @Test public void missingValuesGiveNoReport() {
        assertNull(c.toMa(Integer.MIN_VALUE, true, true));
        assertNull(c.toMa(Long.MIN_VALUE, true, true));
        assertNull(c.toMa(0, true, true));
        assertEquals(0, c.largest());
        c.toMa(500_000, true, true);
        ma(0, c.toMa(0, true, false));   // ölçüm destekleniyorsa 0 geçerli
    }

    // ---- Yön ----

    @Test public void invertedPhone() {
        charging(5, -3_000_000);
        unplugged(40, 400_000);
        ma(2000, c.toMa(-2_000_000, true, true));
        ma(-300, c.toMa(300_000, true, true));   // zayıf USB, batarya boşalıyor
    }

    @Test public void normalPhone() {
        charging(5, 3_000_000);
        unplugged(15, 3_000_000);   // önce geciken değerler
        unplugged(40, -400_000);
        assertEquals(1, c.chargeSign());
        assertEquals(-1, c.idleSign());
        ma(330, c.toMa(330_000, true, true));
        ma(-300, c.toMa(-300_000, true, true));
    }

    @Test public void weakUsbDoesNotChangeSign() {
        charging(5, 3_000_000);
        charging(50, -300_000);
        assertEquals(1, c.chargeSign());
        ma(330, c.toMa(330_000, true, true));
    }

    @Test public void chargingIsPositiveWhileSignUnknown() {
        ma(330, c.toMa(330_000, true, true));
        unplugged(40, 400_000);
        ma(330, c.toMa(330_000, true, true));
    }

    @Test public void phoneWithoutSignUsesChargeState() {
        for (int i = 0; i < 3; i++) {
            charging(12, 2_000_000);
            unplugged(40, 900_000);
        }
        ma(900, c.toMa(900_000, true, true));
        ma(-900, c.toMa(900_000, true, false));
    }

    @Test public void strongChargeNeedsFiveSamplesInARow() {
        charging(4, -1_500_000);
        charging(1, -1_499_000);
        charging(4, -1_500_000);
        assertEquals(0, c.chargeSign());
        charging(1, -1_500_000);
        assertEquals(-1, c.chargeSign());
    }

    @Test public void idleSignSkipsFirstTwentySamples() {
        c.toMa(3_000_000, true, true);   // birim öğrenilsin
        unplugged(29, -400_000);
        assertEquals(0, c.idleSign());
        unplugged(1, -400_000);
        assertEquals(-1, c.idleSign());
    }

    @Test public void pluggingInRestartsIdleLearning() {
        unplugged(29, -400_000);
        c.toMa(-400_000, true, true);
        unplugged(29, -400_000);
        assertEquals(0, c.idleSign());
    }

    @Test public void storedSignsAreUsed() {
        ma(-300, new ChargeCurrent(3_000_000, -1, 1).toMa(300_000, true, true));
        ma(300, new ChargeCurrent(3_000_000, 0, 1).toMa(-300_000, true, false));   // yalnız fişsizden biliniyor
    }
}
