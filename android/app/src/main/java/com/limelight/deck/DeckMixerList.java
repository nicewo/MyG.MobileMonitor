package com.limelight.deck;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.util.ArrayList;
import java.util.List;

/** PC'den gelen uygulama sesleri. Sırayı PC belirler; parmak ekrandayken satırlar yerinde kalır, yalnız değerleri değişir. */
final class DeckMixerList {
    static final class App {
        final String id, name; final int volume, level; final boolean muted, active, solo;
        App(JSONObject o) throws JSONException {
            id = o.getString("id");
            name = o.getString("name");
            volume = o.getInt("volume");
            muted = o.getBoolean("muted");
            // Eski PC bu alanları göndermez
            level = o.optInt("level");
            active = o.optBoolean("active");
            solo = o.optBoolean("solo");
        }
    }

    private final List<App> apps = new ArrayList<>();
    private String latest = "";
    private boolean held;

    List<App> apps() { return apps; }

    int indexOf(String id) {
        for (int i = 0; i < apps.size(); i++) if (apps.get(i).id.equals(id)) return i;
        return -1;
    }

    /** "Yalnız bunu duy" açık olan uygulama ya da null. */
    App solo() {
        for (App a : apps) if (a.solo) return a;
        return null;
    }

    void update(String json) {
        if (json.equals(latest)) return;
        latest = json;
        apply();
    }

    void setHeld(boolean on) {
        if (held == on) return;
        held = on;
        if (!on) apply();
    }

    private void apply() {
        List<App> next = parse(latest);
        if (held) {
            List<App> kept = new ArrayList<>();
            for (App old : apps) kept.add(take(next, old));
            kept.addAll(next);          // yeni uygulamalar sona
            next = kept;
        }
        apps.clear();
        apps.addAll(next);
    }

    private static App take(List<App> from, App old) {
        for (int i = 0; i < from.size(); i++) if (from.get(i).id.equals(old.id)) return from.remove(i);
        return old;
    }

    private static List<App> parse(String json) {
        List<App> l = new ArrayList<>();
        if (json.isEmpty()) return l;
        try {
            JSONArray a = new JSONArray(json);
            for (int i = 0; i < a.length(); i++) l.add(new App(a.getJSONObject(i)));
        } catch (JSONException e) { l.clear(); }
        return l;
    }
}
