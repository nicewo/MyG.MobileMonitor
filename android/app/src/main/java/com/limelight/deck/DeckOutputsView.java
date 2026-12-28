package com.limelight.deck;

import android.annotation.SuppressLint;
import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.os.SystemClock;

/** PC'nin ses çıkışları; dokununca Windows'un varsayılan çıkışı değişir. "Tablet" satırı PC sesini bu cihazda çalar ({@link PcAudioService}). */
@SuppressLint("ViewConstructor")
final class DeckOutputsView extends DeckListTile {
    private final DeckTelemetry data;
    private final DeckOutputList outputs = new DeckOutputList();

    DeckOutputsView(Context c, String widgetId, String title, DeckTelemetry data, Host host) {
        super(c, widgetId, title.isEmpty() ? "Ses çıkışı" : title, "outputs", host);
        this.data = data;
    }

    @Override void refresh() {
        long now = SystemClock.uptimeMillis();
        String before = outputs.notice(now);
        outputs.update(data.get("audio.outputs").text, data.get(DeckTelemetry.TABLET_AUDIO).text, data.deviceId, now);
        String after = outputs.notice(now);
        if (after != null && !after.equals(before)) postInvalidateDelayed(DeckOutputList.NOTICE_MS + 50);
    }

    @Override int count() { return outputs.items().size(); }
    @Override String idAt(int i) { return outputs.items().get(i).id; }
    @Override float minRowHeight() { return 46 * d; }
    @Override String notice() { return outputs.notice(SystemClock.uptimeMillis()); }

    private boolean missing() { return "unavailable".equals(data.get("audio.outputs").status) && !data.offline(); }
    @Override boolean emptyIsError() { return missing(); }
    @Override String emptyText() { return missing() ? "PC'de açık ses çıkışı yok" : data.offline() ? "veri yok" : "…"; }

    @Override void onTap(String id, float x, float y) {
        tick();
        boolean tablet = DeckOutputList.TABLET.equals(id);
        // Tablet seçili ama servis kapanmışsa (uygulama öldü) dokunmak sesi yeniden başlatır
        for (DeckOutputList.Output o : outputs.items()) if (o.id.equals(id) && o.selected && (!tablet || PcAudioService.isRunning())) return;
        outputs.select(id, SystemClock.uptimeMillis());
        host.command(widgetId, tablet ? DeckOutputList.TABLET : "select:" + id, null);
        postInvalidateDelayed(DeckOutputList.PENDING_MS + 50);   // PC geçiremediyse yazı kalksın
    }

    private static String kindIcon(String kind) {
        switch (kind) {
            case "headphones": case "bluetooth": case DeckOutputList.TABLET: return kind;
            case "hdmi": return "win.desktop";
            default: return "outputs";
        }
    }

    @Override void drawRow(Canvas c, int i, float l, float t, float r, float b) {
        DeckOutputList.Output o = outputs.items().get(i), pending = outputs.pending(SystemClock.uptimeMillis());
        boolean waiting = pending != null && pending.id.equals(o.id) && !o.selected;
        float mid = (t + b) / 2, right = r - 16 * d;
        rect.set(l + 8 * d, t + 2 * d, r - 8 * d, b - 2 * d);
        fill.setColor(o.selected ? blue & 0x00FFFFFF | 0x40000000 : isPressed(i) ? track : color(com.limelight.R.color.myg_surface_elevated));
        c.drawRoundRect(rect, 8 * d, 8 * d, fill);
        drawIcon(c, kindIcon(o.kind), l + 28 * d, mid, 22 * d, o.selected ? blue : subtext);
        if (o.selected) drawIcon(c, "check", right - 12 * d, mid, 20 * d, blue);
        else if (waiting) drawText(c, "geçiliyor…", right, mid + 4 * d, 11, subtext, false, Paint.Align.RIGHT, 80 * d);
        drawText(c, o.name, l + 50 * d, mid + 5 * d, 14, o.selected ? blue : text, o.selected, Paint.Align.LEFT, right - (waiting ? 84 : 30) * d - l - 50 * d);
    }
}
