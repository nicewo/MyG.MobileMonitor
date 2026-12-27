package com.limelight.ui;

import java.util.ArrayList;
import java.util.List;

/** Yayın ekranındaki şeritte hangi öğelerin, hangi sırayla görüneceği. */
public final class QuickStripItems {
    public enum Item { DISPLAY, AUDIO, KEYBOARD, MOUSE, ZOOM, WIN, ALT_TAB, COPY_PASTE, CHARGE, DECK, DISCONNECT }

    private QuickStripItems() { }

    /**
     * @param session    PC yayın durumunu bildirdi (eski PC hiç bildirmez)
     * @param audioModes PC'nin sunduğu ses seçeneği sayısı
     * @param mouse      fare modu değiştirilebiliyor
     * @param deck       PC Deck'e geçişi destekliyor
     */
    public static List<Item> visible(boolean session, int audioModes, boolean mouse, boolean deck) {
        List<Item> items = new ArrayList<>();
        for (Item i : Item.values()) {
            if (i == Item.DISPLAY && !session) continue;
            if (i == Item.AUDIO && (!session || audioModes == 0)) continue;
            if (i == Item.MOUSE && !mouse) continue;
            if (i == Item.DECK && !deck) continue;
            items.add(i);
        }
        return items;
    }
}
