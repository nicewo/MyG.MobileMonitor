package com.limelight.deck;

import org.json.JSONArray;
import org.json.JSONObject;

import java.util.ArrayDeque;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.Set;

/** PC'den gelen telemetri durumu. Değer yalnız status == "ok" iken vardır; diğer durumlarda sahte değer gösterilmez. */
public final class DeckTelemetry {
    public static final int HISTORY = 60;

    public static final class Metric {
        public String status = "pending";
        public Double value;
        public String unit = "";
        public final ArrayDeque<Double> history = new ArrayDeque<>();

        public boolean ok() { return "ok".equals(status) && value != null; }

        void push(Double v) {
            history.addLast(v);
            while (history.size() > HISTORY) history.removeFirst();
        }
    }

    private final Map<String, Metric> metrics = new HashMap<>();

    public Metric get(String id) {
        Metric m = metrics.get(id);
        if (m == null) { m = new Metric(); metrics.put(id, m); }
        return m;
    }

    public void clear() { metrics.clear(); }

    /** Bağlantı koptu: son değerler güncel değildir, "veri yok" gösterilir (geçmiş grafiği korunur). */
    public void markOffline() {
        for (Metric m : metrics.values()) { m.status = "unavailable"; m.value = null; }
    }

    public void applySnapshot(JSONObject payload) {
        JSONArray arr = payload.optJSONArray("metrics");
        for (int i = 0; arr != null && i < arr.length(); i++) {
            JSONObject o = arr.optJSONObject(i);
            if (o == null) continue;
            Metric m = get(o.optString("id"));
            m.status = o.optString("status", "pending");
            m.unit = o.optString("unit", "");
            m.value = o.isNull("value") ? null : o.optDouble("value");
            m.history.clear();
            JSONArray h = o.optJSONArray("history");
            for (int j = 0; h != null && j < h.length(); j++) m.push(h.isNull(j) ? null : h.optDouble(j));
        }
    }

    public void applyDelta(JSONObject payload) {
        JSONArray arr = payload.optJSONArray("values");
        for (int i = 0; arr != null && i < arr.length(); i++) {
            JSONObject o = arr.optJSONObject(i);
            if (o == null) continue;
            Metric m = get(o.optString("id"));
            m.status = o.optString("status", "pending");
            m.value = o.isNull("value") ? null : o.optDouble("value");
            m.push(m.ok() ? m.value : null);
        }
    }

    /** Widget tipinin ihtiyaç duyduğu ölçümler (PC'deki TelemetryMetrics.ForWidget ile aynı). */
    public static List<String> metricsFor(String type) {
        List<String> l = new ArrayList<>();
        switch (type) {
            case "cpu": l.add("cpu.usage"); break;
            case "ram": l.add("ram.usage"); l.add("ram.used"); l.add("ram.total"); break;
            case "gpu": l.add("gpu.usage"); l.add("gpu.memoryUsed"); break;
            case "disk": l.add("disk.activity"); l.add("disk.read"); l.add("disk.write"); break;
            case "network": l.add("net.down"); l.add("net.up"); break;
            case "temperature": l.add("cpu.temperature"); l.add("gpu.temperature"); break;
            default: break;
        }
        return l;
    }

    /** Profildeki tüm widget'ların ölçümleri (en çok 32, PC sınırı). */
    public static List<String> metricsForProfile(JSONObject profile) {
        Set<String> ids = new LinkedHashSet<>();
        JSONObject c = profile.optJSONObject("content");
        JSONArray pages = c == null ? null : c.optJSONArray("pages");
        for (int i = 0; pages != null && i < pages.length(); i++) {
            JSONObject p = pages.optJSONObject(i);
            JSONArray ws = p == null ? null : p.optJSONArray("widgets");
            for (int j = 0; ws != null && j < ws.length(); j++) {
                JSONObject w = ws.optJSONObject(j);
                if (w != null) ids.addAll(metricsFor(w.optString("type")));
            }
        }
        List<String> l = new ArrayList<>(ids);
        return l.size() > 32 ? l.subList(0, 32) : l;
    }

    public static String bytes(double b) {
        String[] u = {"B", "KB", "MB", "GB", "TB"};
        int i = 0;
        while (b >= 1024 && i < u.length - 1) { b /= 1024; i++; }
        return String.format(Locale.getDefault(), i == 0 ? "%.0f %s" : "%.1f %s", b, u[i]);
    }

    public static String percent(double v) { return String.format(Locale.getDefault(), "%.0f%%", v); }
}
