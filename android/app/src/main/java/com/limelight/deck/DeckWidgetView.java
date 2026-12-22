package com.limelight.deck;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.RectF;
import android.graphics.Typeface;
import android.view.View;

import androidx.core.content.ContextCompat;

import com.limelight.R;

/**
 * Tek Deck widget'ı: başlık, ana değer, alt satır ve ana ölçümün kısa geçmiş grafiği. Değer yoksa "veri yok",
 * ilk ölçüm bekleniyorsa "…" yazar; sahte değer çizmez.
 */
public final class DeckWidgetView extends View {
    private final String type;
    private final String title;
    private final DeckTelemetry data;
    private final Paint card = new Paint(Paint.ANTI_ALIAS_FLAG), border = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint titleP = new Paint(Paint.ANTI_ALIAS_FLAG), valueP = new Paint(Paint.ANTI_ALIAS_FLAG), subP = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint line = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final RectF rect = new RectF();
    private final Path path = new Path();
    private final float d;

    public DeckWidgetView(Context c, String type, String title, DeckTelemetry data) {
        super(c);
        this.type = type;
        this.title = title == null || title.isEmpty() ? label(type) : title;
        this.data = data;
        d = c.getResources().getDisplayMetrics().density;
        card.setColor(ContextCompat.getColor(c, R.color.myg_card));
        border.setColor(ContextCompat.getColor(c, R.color.myg_card_border));
        border.setStyle(Paint.Style.STROKE);
        border.setStrokeWidth(d);
        titleP.setColor(ContextCompat.getColor(c, R.color.myg_subtext));
        titleP.setTextSize(12 * d);
        valueP.setColor(ContextCompat.getColor(c, R.color.myg_text));
        valueP.setTypeface(Typeface.DEFAULT_BOLD);
        subP.setColor(ContextCompat.getColor(c, R.color.myg_subtext));
        subP.setTextSize(11 * d);
        int blue = ContextCompat.getColor(c, R.color.myg_blue);
        line.setColor(blue & 0x00FFFFFF | 0x66000000);
        line.setStyle(Paint.Style.STROKE);
        line.setStrokeWidth(2 * d);
        setContentDescription(this.title);
    }

    static String label(String type) {
        switch (type) {
            case "cpu": return "CPU";
            case "gpu": return "GPU";
            case "ram": return "RAM";
            case "temperature": return "Sıcaklık";
            case "disk": return "Disk";
            case "network": return "Ağ";
            case "storage": return "Boş alan (C:)";
            case "battery": return "PC pili";
            case "uptime": return "Açık kalma";
            case "process": return "En çok CPU";
            default: return type;
        }
    }

    /** Ana ölçüm: değer metni, grafik ve (yüzde ise) grafik üst sınırı 100. */
    private String mainId() {
        switch (type) {
            case "cpu": return "cpu.usage";
            case "gpu": return "gpu.usage";
            case "ram": return "ram.usage";
            case "disk": return "disk.activity";
            case "network": return "net.down";
            case "temperature": return "cpu.temperature";
            case "storage": return "storage.used";
            case "battery": return "battery.level";
            case "uptime": return "system.uptime";
            case "process": return "process.top";
            default: return null;
        }
    }

    private String format(String id) {
        DeckTelemetry.Metric m = data.get(id);
        if ("unavailable".equals(m.status)) return "veri yok";
        if (!m.ok()) return "…";
        switch (m.unit) {
            case "%": return DeckTelemetry.percent(m.value);
            case "B": return DeckTelemetry.bytes(m.value);
            case "B/s": return DeckTelemetry.bytes(m.value) + "/s";
            case "°C": return Math.round(m.value) + " °C";
            default: return String.valueOf(m.value);
        }
    }

    private String value(String id) {
        DeckTelemetry.Metric m = data.get(id);
        if (!m.ok()) return format(id);
        switch (type) {
            case "network": return "↓ " + format(id);
            case "storage": return format("storage.free");
            case "process": return m.text.isEmpty() ? "…" : m.text;
            case "uptime": {
                long min = Math.round(m.value) / 60, h = min / 60;
                return h >= 24 ? h / 24 + " gün " + h % 24 + " sa" : h > 0 ? h + " sa " + min % 60 + " dk" : min + " dk";
            }
            default: return format(id);
        }
    }

    private String sub() {
        switch (type) {
            case "storage": return format("storage.used") + " dolu";
            case "battery": { DeckTelemetry.Metric m = data.get("battery.charging"); return !m.ok() ? "" : m.value > 0 ? "Prize takılı" : "Pilden çalışıyor"; }
            case "process": return data.get("process.top").ok() ? "CPU " + format("process.top") : "";
            case "ram": return format("ram.used") + " / " + format("ram.total");
            case "gpu": return "Bellek " + format("gpu.memoryUsed");
            case "disk": return "O " + format("disk.read") + " · Y " + format("disk.write");
            case "network": return "↑ " + format("net.up");
            case "temperature": return "GPU " + format("gpu.temperature");
            default: return "";
        }
    }

    @Override protected void onDraw(Canvas c) {
        float w = getWidth(), h = getHeight(), pad = 12 * d;
        rect.set(d / 2, d / 2, w - d / 2, h - d / 2);
        c.drawRoundRect(rect, 10 * d, 10 * d, card);
        c.drawRoundRect(rect, 10 * d, 10 * d, border);

        String id = mainId();
        if (id != null && !type.equals("uptime") && !type.equals("process") && !type.equals("storage")) drawSpark(c, data.get(id), pad, h * 0.45f, w - pad, sub().isEmpty() ? h - pad : h - pad - 15 * d);

        c.drawText(ellipsize(title, titleP, w - 2 * pad), pad, pad + titleP.getTextSize(), titleP);
        String value = id == null ? "" : value(id);
        valueP.setTextSize(Math.min(26 * d, h * 0.28f));
        c.drawText(ellipsize(value, valueP, w - 2 * pad), pad, pad + titleP.getTextSize() + 6 * d + valueP.getTextSize(), valueP);
        String s = sub();
        if (!s.isEmpty()) c.drawText(ellipsize(s, subP, w - 2 * pad), pad, h - pad, subP);
    }

    private void drawSpark(Canvas c, DeckTelemetry.Metric m, float l, float t, float r, float b) {
        if (m.history.size() < 2) return;
        double max = "%".equals(m.unit) ? 100 : 0;
        for (Double v : m.history) if (v != null) max = Math.max(max, v);
        if (max <= 0) return;
        int n = m.history.size(), i = 0;
        float step = (r - l) / (DeckTelemetry.HISTORY - 1), x0 = r - step * (n - 1);
        path.reset();
        boolean open = false;
        for (Double v : m.history) {
            float x = x0 + step * i++;
            if (v == null) { open = false; continue; }   // veri olmayan aralık boş kalır
            float y = (float) (b - (b - t) * Math.min(1, v / max));
            if (open) path.lineTo(x, y); else { path.moveTo(x, y); open = true; }
        }
        c.drawPath(path, line);   // metnin arkasında kalır; yarı saydam olduğu için yazı okunur
    }

    static String ellipsize(String s, Paint p, float max) {
        if (p.measureText(s) <= max) return s;
        while (s.length() > 1 && p.measureText(s + "…") > max) s = s.substring(0, s.length() - 1);
        return s + "…";
    }
}
