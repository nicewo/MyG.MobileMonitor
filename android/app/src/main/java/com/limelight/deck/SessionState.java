package com.limelight.deck;

import org.json.JSONArray;
import org.json.JSONObject;

import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.List;

/** PC'nin bildirdiği yayın durumu ({@code session.state}): hangi ekran yayınlanıyor, ses nerede çalıyor, hangileri seçilebilir. */
public final class SessionState {
    public static final String EXTEND = "extend", MIRROR = "mirror";
    public static final String PC = "pc", TABLET = "tablet", BOTH = "both";
    /** Gösterim sırası. */
    private static final List<String> AUDIO_ORDER = Arrays.asList(PC, TABLET, BOTH);

    /** Yinelenebilecek PC ekranı; {@link #id} yalnız PC'ye geri gönderilir. */
    public static final class Screen {
        public final String id, name;
        public final boolean primary;

        public Screen(String id, String name, boolean primary) {
            this.id = id;
            this.name = name;
            this.primary = primary;
        }
    }

    public final String display;
    /** Yinelenen ekran; Genişlet'te null. */
    public final String screen;
    public final List<Screen> screens;
    /** false: izin yok, yayın yok ya da ikinci bir tablet yayın alıyor. */
    public final boolean canSwitch;
    public final String audio;
    /** Şu an seçilebilen ses yönleri; boşsa bu cihaz sesi değiştiremez. */
    public final List<String> audioModes;
    /** PC'nin yerel adresleri, önce ağ sonra kablo; eski PC bildirmez. */
    public final List<String> addresses;
    /** Wi-Fi'ye geçen yayının bit hızı tavanı (Kbps); bildirilmediyse 0. */
    public final int wifiMaxKbps;

    public SessionState(String display, String screen, List<Screen> screens, boolean canSwitch, String audio, List<String> audioModes,
                        List<String> addresses, int wifiMaxKbps) {
        this.addresses = Collections.unmodifiableList(new ArrayList<>(addresses));
        this.wifiMaxKbps = wifiMaxKbps;
        this.display = display;
        this.screen = screen;
        this.screens = Collections.unmodifiableList(new ArrayList<>(screens));
        this.canSwitch = canSwitch;
        this.audio = audio;
        List<String> known = new ArrayList<>(AUDIO_ORDER);
        known.retainAll(audioModes);
        this.audioModes = Collections.unmodifiableList(known);
    }

    public static SessionState parse(JSONObject o) {
        List<Screen> screens = new ArrayList<>();
        JSONArray a = o.optJSONArray("screens");
        for (int i = 0; a != null && i < a.length(); i++) {
            JSONObject s = a.optJSONObject(i);
            if (s != null) screens.add(new Screen(s.optString("id"), s.optString("name"), s.optBoolean("primary")));
        }
        return new SessionState(o.optString("display", EXTEND), o.isNull("screen") ? null : o.optString("screen"),
                screens, o.optBoolean("canSwitch"), o.optString("audio", BOTH), strings(o, "audioModes"),
                strings(o, "addresses"), o.optInt("wifiMaxKbps"));
    }

    private static List<String> strings(JSONObject o, String key) {
        List<String> l = new ArrayList<>();
        JSONArray a = o.optJSONArray(key);
        for (int i = 0; a != null && i < a.length(); i++) l.add(a.optString(i));
        return l;
    }

    public boolean isMirrored() { return MIRROR.equals(display); }

    /** "PC" seçiliyken tablet kendi çıkışını kısar. */
    public boolean mutesTablet() { return PC.equals(audio); }

    /** Yinelenen ekran listede yoksa (izin yok, ekran çekildi) null. */
    public Screen mirroredScreen() {
        for (Screen s : screens) if (s.id.equals(screen)) return s;
        return null;
    }

    /** Yayınlanan ekran değişti mi. İlk durum değişiklik sayılmaz. */
    public static boolean displayChanged(SessionState before, SessionState after) {
        if (before == null || after == null) return false;
        if (before.isMirrored() != after.isMirrored()) return true;
        return after.isMirrored() && after.screen != null && !after.screen.equals(before.screen);
    }
}
