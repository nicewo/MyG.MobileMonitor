package com.limelight.deck;

import static org.junit.Assert.*;

import org.junit.Test;

import java.util.Arrays;
import java.util.Collections;

/** PC sesinin titreşim tamponu ve yeniden bağlanırken denenecek adresler. */
public class PcAudioTest {
    private final PcmBuffer b = new PcmBuffer();
    private int sent;

    private void offer(int count) {
        for (int i = 0; i < count; i++) {
            byte[] c = new byte[PcmBuffer.CHUNK_BYTES];
            c[0] = (byte) ++sent;
            b.offer(c);
        }
    }

    private int poll() {
        byte[] c = b.poll();
        return c == null ? -1 : c[0];
    }

    @Test public void startsOnlyWhenFilledToTarget() {
        offer(PcmBuffer.START - 1);
        assertNull(b.poll());
        offer(1);
        for (int i = 1; i <= PcmBuffer.START; i++) assertEquals(i, poll());
    }

    @Test public void backlogIsSkippedToTheNewest() {
        offer(PcmBuffer.START + PcmBuffer.SLACK);
        assertEquals(PcmBuffer.START + PcmBuffer.SLACK, b.size());
        offer(1);
        assertEquals(PcmBuffer.START, b.size());
        assertEquals(sent - PcmBuffer.START + 1, poll());
    }

    @Test public void delayStaysBoundedAfterLongBurst() {
        offer(100);
        assertTrue(b.size() <= PcmBuffer.MAX + PcmBuffer.SLACK);
    }

    @Test public void underrunRaisesTargetUpToLimit() {
        for (int round = 0; round < 10; round++) {
            offer(b.target());
            while (b.poll() != null) { }
        }
        assertEquals(PcmBuffer.MAX, b.target());
    }

    @Test public void endOfSoundIsNotAnUnderrun() {
        offer(PcmBuffer.START);
        assertNotNull(b.poll());
        b.offer(new byte[0]);
        while (b.poll() != null) { }
        assertEquals(PcmBuffer.START, b.target());
        offer(1);                          // yeni ses yine dolmayı bekler
        assertNull(b.poll());
        b.offer(new byte[0]);              // çok kısa ses yutulmaz
        assertNotNull(b.poll());
    }

    @Test public void calmPlaybackLowersTarget() {
        offer(PcmBuffer.START);
        for (int i = 0; i < PcmBuffer.CALM * 5; i++) { assertNotNull(b.poll()); offer(1); }
        assertEquals(PcmBuffer.MIN, b.target());
        assertTrue(b.size() <= PcmBuffer.MIN + 1);   // küçülen hedefin fazlası da atıldı
    }

    @Test public void steadyExcessFromClockDriftIsDropped() {
        offer(PcmBuffer.START + 4);
        for (int i = 0; i < PcmBuffer.WINDOW * 2; i++) { assertNotNull(b.poll()); offer(1); }
        assertTrue(b.size() <= PcmBuffer.START + 1);
    }

    @Test public void clearedAndMalformedSoundIsNotPlayed() {
        offer(PcmBuffer.START);
        b.clear();
        assertNull(b.poll());
        b.offer(new byte[10]);
        assertEquals(0, b.size());
    }

    @Test public void lastWorkingAddressIsTriedFirst() {
        assertEquals(Arrays.asList("192.168.1.5", "192.168.42.10"),
                PcAddresses.order("192.168.1.5", false, Arrays.asList("192.168.42.10", "192.168.1.5", "")));
        assertEquals(Collections.singletonList("192.168.1.5"), PcAddresses.order("192.168.1.5", false, Collections.<String>emptyList()));
    }

    @Test public void unpluggedCableAddressIsTriedLast() {
        assertEquals(Arrays.asList("192.168.1.5", "192.168.42.10"),
                PcAddresses.order("192.168.42.10", true, Arrays.asList("192.168.42.10", "192.168.1.5")));
    }
}
