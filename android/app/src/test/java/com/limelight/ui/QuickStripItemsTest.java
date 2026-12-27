package com.limelight.ui;

import static org.junit.Assert.*;

import com.limelight.ui.QuickStripItems.Item;

import org.junit.Test;

import java.util.Arrays;
import java.util.List;

public class QuickStripItemsTest {
    @Test public void everythingInOrder() {
        assertEquals(Arrays.asList(Item.DISPLAY, Item.AUDIO, Item.KEYBOARD, Item.MOUSE, Item.ZOOM, Item.WIN, Item.ALT_TAB,
                Item.COPY_PASTE, Item.CHARGE, Item.DECK, Item.DISCONNECT), QuickStripItems.visible(true, 3, true, true));
    }

    @Test public void oldPcHasNoDisplayAndAudio() {
        List<Item> items = QuickStripItems.visible(false, 0, true, true);
        assertFalse(items.contains(Item.DISPLAY));
        assertFalse(items.contains(Item.AUDIO));
        assertEquals(Item.KEYBOARD, items.get(0));
    }

    @Test public void audioNeedsModes() {
        List<Item> items = QuickStripItems.visible(true, 0, true, true);
        assertTrue(items.contains(Item.DISPLAY));
        assertFalse(items.contains(Item.AUDIO));
    }

    @Test public void mouseAndDeckAreOptional() {
        List<Item> items = QuickStripItems.visible(true, 1, false, false);
        assertFalse(items.contains(Item.MOUSE));
        assertFalse(items.contains(Item.DECK));
        assertEquals(Item.DISCONNECT, items.get(items.size() - 1));
    }
}
