package com.limelight.deck;

import static org.junit.Assert.*;

import org.junit.Test;

public class DeckPageFollowTest {
    private final DeckPageFollow f = new DeckPageFollow();

    @Test public void switchesOnlyAfterEightSecondsInFront() {
        f.focus("web", 0);
        assertNull(f.program(2_999));
        assertEquals("web", f.program(3_000));
        assertFalse(f.due(7_999, false));
        assertTrue(f.due(8_000, false));
        assertFalse(f.due(9_000, false));          // bir kez
    }

    @Test public void shortWindowsAreNotAProgramChange() {
        f.focus("web", 0);
        f.focus(null, 5_000);
        f.focus("web", 6_000);
        assertEquals("web", f.program(6_000));
        assertTrue(f.due(8_000, false));           // süre baştan başlamaz
        f.manual(9_000);
        f.focus(null, 10_000);
        f.focus("web", 11_000);
        assertFalse(f.due(60_000, false));         // elle seçim korunur
    }

    @Test public void waitsForTouchEditingAndDialogs() {
        f.focus("web", 0);
        f.touch(true, 1_000);
        assertFalse(f.due(30_000, false));
        f.touch(false, 30_000);
        assertFalse(f.due(44_999, false));
        assertFalse(f.due(45_000, true));
        assertTrue(f.due(45_000, false));
    }

    @Test public void manualChoiceHoldsUntilProgramChanges() {
        f.focus("web", 0);
        f.manual(4_000);
        assertFalse(f.due(20_000, false));
        f.focus(null, 20_000);
        assertFalse(f.due(27_999, false));         // çıkışta da 8 sn
        assertTrue(f.due(28_000, false));
        assertNull(f.program(28_000));
    }

    @Test public void manualChoiceRightAfterAltTabWins() {
        f.focus("web", 0);
        f.manual(1_000);                            // program henüz geçerli sayılmadı
        assertFalse(f.due(20_000, false));
        f.focus("isp", 20_000);
        assertTrue(f.due(28_000, false));
    }

    @Test public void resetForgetsProgram() {
        f.focus("web", 0);
        f.reset();
        assertNull(f.program(10_000));
        assertFalse(f.due(10_000, false));
    }
}
