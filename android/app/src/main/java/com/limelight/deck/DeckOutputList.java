package com.limelight.deck;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.util.ArrayList;
import java.util.List;

/** PC'nin ses çıkışları, seçimin beklenen sonucu ve kaybolan cihaz uyarısı. Zaman dışarıdan verilir. */
final class DeckOutputList {
    static final long PENDING_MS = 3_000, NOTICE_MS = 10_000;

    static final class Output {
        final String id, name, kind; final boolean selected, hidden;
        Output(JSONObject o) throws JSONException {
            id = o.getString("id");
            name = o.getString("name");
            kind = o.optString("kind");
            selected = o.optBoolean("selected");
            hidden = o.optBoolean("hidden");
        }
        private Output(String name, boolean selected) {
            id = kind = TABLET;
            this.name = name;
            this.selected = selected;
            hidden = true;   // satırın kalkması (yayın başladı) cihaz kopması değildir
        }
    }

    /** "Tablet" satırının kimliği, türü ve PC'ye giden komutu. */
    static final String TABLET = "tablet";

    private List<Output> items = new ArrayList<>();
    private String latest = "", notice;
    private Output pending;
    private long pendingUntil, noticeUntil;

    List<Output> items() { return items; }

    private static Output find(List<Output> l, String id) {
        for (Output o : l) if (o.id.equals(id)) return o;
        return null;
    }

    private static Output selected(List<Output> l) {
        for (Output o : l) if (o.selected) return o;
        return null;
    }

    void update(String json, long now) { update(json, "", "", now); }

    /**
     * @param tablet   audio.tablet ölçümü; boş: PC desteklemiyor ya da ses yayından gidiyor, satır yok
     * @param deviceId bu cihazın PC'deki kimliği
     */
    void update(String json, String tablet, String deviceId, long now) {
        String all = json + '\n' + tablet + '\n' + deviceId;
        if (all.equals(latest)) return;
        latest = all;
        List<Output> next = parse(json);
        Output row = next.isEmpty() ? null : tabletRow(tablet, deviceId);
        if (row != null) next.add(row);
        Output was = selected(items), is = selected(next), wanted = pending(now);
        if (!next.isEmpty()) {   // boş liste: bağlantı koptu ya da hiç çıkış yok; onu ayrı yazı anlatır
            boolean done = is != null && wanted != null && is.id.equals(wanted.id);
            Output lost = wanted != null && find(next, wanted.id) == null ? wanted
                    // Gizli cihaz yalnız kullanımdayken listelenir: listeden çıkması kaybolduğunu göstermez
                    : was != null && !was.hidden && !done && find(next, was.id) == null ? was : null;
            if (lost != null) {
                notice = lost.name + " artık bağlı değil · " + (is != null ? "ses şimdi: " + is.name : "çıkış seç");
                noticeUntil = now + NOTICE_MS;
            }
            if (done || lost != null && lost == wanted) pending = null;
        }
        items = next;
    }

    /** Kullanıcı seçti; PC'nin yeni listesi gelene kadar "geçiliyor" gösterilir. */
    void select(String id, long now) {
        pending = find(items, id);
        pendingUntil = now + PENDING_MS;
        notice = null;
    }

    Output pending(long now) { return now < pendingUntil ? pending : null; }
    String notice(long now) { return now < noticeUntil ? notice : null; }

    /** Ses başka tabletteyse satır seçili görünmez, o tabletin adını yazar; dokununca ses buraya geçer. */
    private static Output tabletRow(String json, String deviceId) {
        if (json.isEmpty()) return null;
        try {
            JSONObject o = new JSONObject(json);
            boolean selected = o.optBoolean("selected"), own = selected && deviceId.equals(o.optString("device"));
            return new Output(selected && !own ? o.getString("name") + " · " + o.optString("deviceName") : o.getString("name"), own);
        } catch (JSONException e) { return null; }
    }

    private static List<Output> parse(String json) {
        List<Output> l = new ArrayList<>();
        if (json.isEmpty()) return l;
        try {
            JSONArray a = new JSONArray(json);
            for (int i = 0; i < a.length(); i++) l.add(new Output(a.getJSONObject(i)));
        } catch (JSONException e) { l.clear(); }
        return l;
    }
}
