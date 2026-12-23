package com.limelight.deck;

import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.util.Base64;

import org.json.JSONArray;
import org.json.JSONObject;

import java.util.Map;

/** PC'de tanımlı kısayolların adı ve simgesi. Hedefleri tablete gönderilmez. */
final class DeckShortcuts {
    static final String PREFIX = "shortcut:";

    static final class Item {
        final String title, iconId;
        final Bitmap icon;
        Item(String title, String iconId, Bitmap icon) { this.title = title; this.iconId = iconId; this.icon = icon; }
    }

    private final Map<String, Item> items = new java.util.LinkedHashMap<>();

    /** @return kısayol eylemi değilse null */
    Item find(String action) { return action != null && action.startsWith(PREFIX) ? items.get(action.substring(PREFIX.length())) : null; }

    /** Kimlik → kısayol, PC'deki sırayla. */
    Map<String, Item> all() { return items; }

    void apply(JSONObject payload) {
        items.clear();
        JSONArray arr = payload.optJSONArray("shortcuts");
        for (int i = 0; arr != null && i < arr.length(); i++) {
            JSONObject o = arr.optJSONObject(i);
            if (o == null) continue;
            Bitmap b = null;
            if (!o.isNull("icon"))
                try {
                    byte[] png = Base64.decode(o.optString("icon"), Base64.DEFAULT);
                    b = BitmapFactory.decodeByteArray(png, 0, png.length);
                } catch (IllegalArgumentException ignored) { }   // bozuk simge: genel simge çizilir
            items.put(o.optString("id"), new Item(o.optString("title"), o.optString("kind", "app"), b));
        }
    }

    /** Profilde kısayol düğmesi var mı; yoksa listeyi istemeye gerek yok. */
    static boolean usedIn(JSONObject profile) { return profile.toString().contains("\"" + PREFIX); }
}
