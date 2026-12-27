package com.limelight;

import static org.junit.Assert.*;

import com.limelight.LinkRoaming.State;

import org.junit.Test;

import java.util.Arrays;
import java.util.Collections;

/** Kablo ile Wi-Fi arasında geçiş: kopma, yeniden deneme, kabloya dönüş, gevşek kablo, kullanıcının kesmesi. */
public class LinkRoamingTest {
    private static final int NETWORK_ERROR = -1;

    private static LinkRoaming streaming(boolean cable) {
        LinkRoaming r = new LinkRoaming(true);
        r.onConnected(cable, 0);
        return r;
    }

    /** Kablo ağı 5 sn durunca dönüş istenir. */
    private static boolean cableReturns(LinkRoaming r, long now) {
        return r.shouldReturnToCable(true, now) || r.shouldReturnToCable(true, now + 5_000);
    }

    @Test public void cableGoneReconnectsAtOnceThenBacksOff() {
        LinkRoaming r = streaming(true);
        assertTrue(r.onLost(100_000));
        assertEquals(State.RECONNECTING, r.state());
        long[] expected = {0, 500, 1_000, 2_000, 3_000, 3_000};
        for (long e : expected) assertEquals(e, r.nextDelay(100_000));
        r.onConnected(false, 102_000);
        assertEquals(State.STREAMING, r.state());
        assertFalse(r.isOnCable());
    }

    @Test public void lostTwiceIsOneReconnect() {
        LinkRoaming r = streaming(true);
        assertTrue(r.onLost(1_000));
        assertFalse(r.onLost(1_100));   // ağ kontrolü ve kopma bildirimi art arda gelebilir
    }

    @Test public void withoutWifiItFailsAfterThirtySecondsAndCanBeRetried() {
        LinkRoaming r = streaming(true);
        r.onLost(100_000);
        assertEquals(0, r.nextDelay(100_000));
        assertEquals(500, r.nextDelay(129_000));
        assertEquals(-1, r.nextDelay(129_500));
        assertEquals(State.FAILED, r.state());
        assertFalse(r.handles(NETWORK_ERROR));
        assertTrue(r.retry(200_000));
        assertEquals(0, r.nextDelay(200_000));
        assertEquals(30_000, r.remaining(200_000));
        assertEquals(0, r.remaining(300_000));
    }

    @Test public void shortReconnectDoesNotRestartTheClock() {
        LinkRoaming r = streaming(false);
        r.onLost(100_000);
        r.onConnected(false, 120_000);
        r.onLost(125_000);
        assertEquals(5_000, r.remaining(125_000));
        r.onConnected(false, 126_000);
        r.onLost(136_000);
        assertEquals(30_000, r.remaining(136_000));
    }

    @Test public void userDisconnectNeverReconnects() {
        LinkRoaming r = streaming(true);
        r.stop();
        assertFalse(r.onLost(1_000));
        assertFalse(r.handles(NETWORK_ERROR));
        r.onConnected(false, 2_000);   // geç kalan bağlantı
        assertEquals(State.ENDED, r.state());
        assertFalse(r.retry(3_000));
    }

    @Test public void onlyNetworkErrorsAreHandled() {
        LinkRoaming r = new LinkRoaming(true);
        assertFalse(r.handles(NETWORK_ERROR));   // ilk bağlantı daha kurulmadı
        r.onConnected(false, 0);
        assertTrue(r.handles(NETWORK_ERROR));
        assertFalse(r.handles(0));               // PC bilerek bitirdi
        assertFalse(r.handles(-104));
        assertFalse(r.handles(-100));
        r.onLost(1_000);
        r.onConnected(false, 2_000);
        assertTrue(r.handles(-100));             // yeni bağlanılan Wi-Fi'de görüntü gelmedi
    }

    @Test public void returnsToCableAfterFiveStableSeconds() {
        LinkRoaming r = streaming(false);
        assertFalse(r.shouldReturnToCable(true, 10_000));
        assertFalse(r.shouldReturnToCable(true, 14_999));
        assertFalse(r.shouldReturnToCable(false, 15_000));   // bir an koptu: baştan
        assertFalse(r.shouldReturnToCable(true, 15_500));
        assertTrue(r.shouldReturnToCable(true, 20_500));
        assertTrue(r.beginReturn(20_500));
        r.onConnected(true, 21_500);
        assertTrue(r.isOnCable());
        assertFalse(cableReturns(r, 30_000));
    }

    @Test public void settingOffStaysOnWifi() {
        LinkRoaming r = new LinkRoaming(false);
        r.onConnected(false, 0);
        assertFalse(cableReturns(r, 10_000));
        r.onUsb(true, 10_000);
        assertFalse(r.suspend(11_000));
    }

    @Test public void looseCableStaysOnWifiForFiveMinutes() {
        LinkRoaming r = streaming(true);
        r.onLost(100_000);
        r.onConnected(false, 101_000);           // 1. geçiş
        assertTrue(cableReturns(r, 105_000));
        r.beginReturn(110_000);
        r.onConnected(true, 111_000);            // 2.
        r.onLost(115_000);
        r.onConnected(false, 116_000);           // 3.: bir dakikada ikiden fazla
        assertFalse(cableReturns(r, 120_000));   // bekleme 125. saniyede başlar
        assertFalse(cableReturns(r, 400_000));
        assertTrue(cableReturns(r, 425_000));
    }

    @Test public void failedReturnIsNotRepeatedAtOnce() {
        LinkRoaming r = streaming(false);
        assertTrue(r.beginReturn(100_000));
        r.onConnected(false, 110_000);
        assertFalse(cableReturns(r, 200_000));
        assertTrue(cableReturns(r, 410_000));
    }

    @Test public void suspendsOnlyRightAfterPluggingOnWifi() {
        LinkRoaming r = streaming(false);
        assertFalse(r.suspend(1_000));           // kablo takılmadı: ekrandan çıkan kullanıcıdır
        r.onUsb(true, 100_000);
        assertFalse(r.suspend(160_000));
        assertTrue(r.suspend(120_000));
        assertTrue(r.suspend(120_100));
        assertFalse(r.handles(NETWORK_ERROR));
        assertTrue(r.resume(130_000));
        assertEquals(State.RECONNECTING, r.state());
        assertEquals(30_000, r.remaining(130_000));

        LinkRoaming cable = streaming(true);
        cable.onUsb(true, 1_000);
        assertFalse(cable.suspend(2_000));
    }

    @Test public void addressesAreTriedWifiFirstWithoutRepeats() {
        assertEquals(Arrays.asList("192.168.1.20", "10.0.0.5", "192.168.42.10"),
                LinkRoaming.candidates(null, Arrays.asList("192.168.1.20", "192.168.42.10"), Arrays.asList("10.0.0.5", "192.168.1.20", ""),
                        Collections.singleton("192.168.42.10")));
        // PC'nin adresi değişti: eskisi önce, bildirilen yenisi ardından denenir
        assertEquals(Arrays.asList("192.168.1.20", "192.168.1.30"),
                LinkRoaming.candidates("192.168.1.20", Collections.singletonList("192.168.1.30"), Collections.<String>emptyList(), Collections.<String>emptySet()));
    }

    @Test public void cableBitrateIsNotCarriedToWifi() {
        assertEquals(50_000, LinkRoaming.bitrate(true, true, 50_000, 5_000, 15_000));
        assertEquals(15_000, LinkRoaming.bitrate(false, false, 50_000, 5_000, 15_000));
        assertEquals(5_000, LinkRoaming.bitrate(false, true, 50_000, 5_000, 15_000));
        assertEquals(50_000, LinkRoaming.bitrate(false, false, 50_000, 5_000, 0));   // eski PC tavan bildirmez
    }
}
