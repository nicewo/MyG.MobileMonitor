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
    }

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

    void update(String json, long now) {
        if (json.equals(latest)) return;
        latest = json;
        List<Output> next = parse(json);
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
