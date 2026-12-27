package com.limelight.deck;

import static org.junit.Assert.*;

import com.limelight.deck.ChargePolicy.Subscription;

import org.junit.Test;

/** Arka plan şarj servisinin kararları: çalışma, aralık, yeniden bağlanma, hangi oturum raporlar. */
public class ChargePolicyTest {
    @Test public void runsOnlyWithSettingAndPc() {
        assertTrue(ChargePolicy.shouldRun(true, true, false, false));
        assertFalse(ChargePolicy.shouldRun(false, true, false, true));
        assertFalse(ChargePolicy.shouldRun(true, false, false, true));
    }

    @Test public void pausedByPcIsAskedAgainWhenAppOpens() {
        assertFalse(ChargePolicy.shouldRun(true, true, true, false));   // ör. cihaz yeniden başladı
        assertTrue(ChargePolicy.shouldRun(true, true, true, true));
    }

    @Test public void reportPeriod() {
        assertEquals(5_000, ChargePolicy.reportPeriod(true, true));
        assertEquals(5_000, ChargePolicy.reportPeriod(true, false));
        assertEquals(15_000, ChargePolicy.reportPeriod(false, true));
        assertEquals(0, ChargePolicy.reportPeriod(false, false));
    }

    @Test public void retryDelaysGrowToFiveMinutes() {
        long[] expected = {5_000, 15_000, 60_000, 300_000, 300_000};
        for (int i = 0; i < expected.length; i++) assertEquals(expected[i], ChargePolicy.retryDelay(i));
        assertEquals(300_000, ChargePolicy.retryDelay(1_000));
    }

    @Test public void modeLinkReportsFirst() {
        assertTrue(ChargePolicy.serviceReports(true, false, 5_000));
        assertFalse(ChargePolicy.serviceReports(true, true, 5_000));
        assertFalse(ChargePolicy.serviceReports(false, false, 5_000));
        assertFalse(ChargePolicy.serviceReports(true, false, 0));
    }

    @Test public void wakeLockOnlyWithScreenOffAndPlugged() {
        assertTrue(ChargePolicy.needsWakeLock(false, true));
        assertFalse(ChargePolicy.needsWakeLock(false, false));
        assertFalse(ChargePolicy.needsWakeLock(true, true));
        assertFalse(ChargePolicy.needsWakeLock(true, false));
    }

    @Test public void modeSubscriptionUpdatesStoredPc() {
        assertEquals(Subscription.SAVE, ChargePolicy.onModeSubscribe(true, true, false));
        assertEquals(Subscription.SAVE, ChargePolicy.onModeSubscribe(true, true, true));
        assertEquals(Subscription.PAUSE, ChargePolicy.onModeSubscribe(false, true, true));
        assertEquals(Subscription.IGNORE, ChargePolicy.onModeSubscribe(false, true, false));
        assertEquals(Subscription.FORGET, ChargePolicy.onModeSubscribe(true, false, true));   // PC eski sürüme dönmüş
        assertEquals(Subscription.IGNORE, ChargePolicy.onModeSubscribe(true, false, false));
    }
}
