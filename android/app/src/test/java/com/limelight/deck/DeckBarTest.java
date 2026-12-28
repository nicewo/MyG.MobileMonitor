package com.limelight.deck;

import static org.junit.Assert.*;

import com.limelight.deck.DeckBar.Area;

import org.junit.Test;

public class DeckBarTest {
    private final DeckBar b = new DeckBar();

    private void tap(Area area, long now) { b.down(area, false); b.up(0, 0, now); }

    @Test public void introHidesAfterThreeSeconds() {
        b.show(0, DeckBar.INTRO_MS);
        b.tick(2_999);
        assertTrue(b.visible());
        b.tick(3_000);
        assertFalse(b.visible());
    }

    @Test public void handleTapOpensAndNeverReachesTiles() {
        b.down(Area.HANDLE, false);
        assertTrue(b.swallows());
        assertFalse(b.visible());
        b.up(2, 3, 100);
        assertTrue(b.swallows());
        assertTrue(b.visible());
        b.tick(4_099);
        assertTrue(b.visible());
        b.tick(4_100);
        assertFalse(b.visible());
    }

    @Test public void slidingOffTheHandleDoesNotOpen() {
        b.down(Area.HANDLE, false);
        assertFalse(b.move(60, 5, 10));
        b.up(60, 5, 20);
        assertFalse(b.visible());
        assertTrue(b.swallows());
    }

    @Test public void pullingDownFromEdgeOpensOnce() {
        b.down(Area.EDGE, false);
        assertFalse(b.swallows());                 // kısa dokunuş karoya gider
        assertFalse(b.move(0, 15, 10));
        assertFalse(b.move(40, 20, 20));           // yatay: sayfa kaydırma
        assertTrue(b.move(5, 30, 30));
        assertTrue(b.swallows());
        assertFalse(b.move(5, 40, 40));
        b.up(5, 40, 50);
        assertTrue(b.visible());
    }

    @Test public void edgeTapAndOtherPullsDoNothing() {
        tap(Area.EDGE, 10);
        assertFalse(b.visible());
        b.down(Area.OTHER, false);
        assertFalse(b.move(0, 200, 10));
        assertFalse(b.swallows());
    }

    @Test public void firstTouchOutsideOnlyCloses() {
        b.show(0, DeckBar.IDLE_MS);
        b.down(Area.OTHER, false);
        assertFalse(b.visible());
        assertTrue(b.swallows());
        assertFalse(b.move(0, 50, 10));
        b.up(0, 50, 20);
        assertTrue(b.swallows());
        b.down(Area.OTHER, false);
        assertFalse(b.swallows());
    }

    @Test public void touchingTheBarRestartsTheTimer() {
        b.show(0, DeckBar.IDLE_MS);
        b.down(Area.BAR, false);
        assertFalse(b.swallows());
        b.tick(9_000);                             // parmak hâlâ çubukta
        assertTrue(b.visible());
        b.up(0, 0, 9_000);
        b.tick(12_999);
        assertTrue(b.visible());
        b.tick(13_000);
        assertFalse(b.visible());
    }

    @Test public void pickingAPageClosesAfterOneSecond() {
        b.show(0, DeckBar.IDLE_MS);
        tap(Area.BAR, 1_000);
        b.picked(1_000);
        b.tick(1_999);
        assertTrue(b.visible());
        b.tick(2_000);
        assertFalse(b.visible());
        b.picked(3_000);
        assertFalse(b.visible());
    }

    @Test public void wakingTouchChangesNothing() {
        b.down(Area.HANDLE, true);
        assertTrue(b.swallows());
        assertFalse(b.move(0, 80, 10));
        b.up(0, 0, 20);
        assertFalse(b.visible());
        b.openMenu(0);
        b.down(Area.OTHER, true);
        assertTrue(b.menuOpen());
    }

    @Test public void menuClosesFirstOnOutsideTouch() {
        b.openMenu(0);
        tap(Area.MENU, 100);
        assertTrue(b.menuOpen());
        b.down(Area.BAR, false);                   // dişliye yeniden dokunma menüyü geri açmaz
        assertTrue(b.swallows());
        assertFalse(b.menuOpen());
        assertTrue(b.visible());
        b.openMenu(200);
        b.down(Area.OTHER, false);
        assertTrue(b.swallows());
        assertFalse(b.menuOpen());
        assertFalse(b.visible());
    }

    @Test public void backClosesMenuOrBarBeforeLeaving() {
        assertFalse(b.back());
        b.openMenu(0);
        assertTrue(b.back());
        assertFalse(b.visible());
        assertFalse(b.back());
        b.setPinned(true);
        assertFalse(b.back());
        b.openMenu(0);
        assertTrue(b.back());
        assertTrue(b.visible());
        assertFalse(b.back());
    }

    @Test public void pinnedOrEditingStaysAndLetsTilesWork() {
        b.setEditing(true);
        b.tick(60_000);
        assertTrue(b.visible());
        b.down(Area.OTHER, false);
        assertFalse(b.swallows());
        b.setPinned(true);
        b.setEditing(false);
        assertTrue(b.visible());
        b.openMenu(60_000);
        b.tick(70_000);
        assertFalse(b.menuOpen());
        assertTrue(b.visible());
        b.setPinned(false);
        assertFalse(b.visible());
    }
}
