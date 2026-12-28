package com.limelight.deck;

import android.annotation.SuppressLint;
import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.os.SystemClock;

import java.util.Locale;

/** PC'de ses kullanan uygulamalar: kaydırıcı, sustur düğmesi ve ses göstergesi. Satırı basılı tutmak yalnız o uygulamayı duyurur. */
@SuppressLint("ViewConstructor")
final class DeckMixerView extends DeckListTile {
    private static final long SEND_MS = 150, HOLD_MS = 1_800;
    private static final int[] BADGES = {0xFF2E7D6B, 0xFF7A4FB5, 0xFFB5563C, 0xFF3F6FB5, 0xFF8A7A2E, 0xFFA84672};

    private final DeckTelemetry data;
    private final DeckMixerList apps = new DeckMixerList();
    private String dragId;
    private float dragValue;
    private long holdUntil, lastSent;

    DeckMixerView(Context c, String widgetId, String title, DeckTelemetry data, Host host) {
        super(c, widgetId, title.isEmpty() ? "Uygulama sesleri" : title, "mixer", host);
        this.data = data;
    }

    @Override void refresh() { apps.update(data.get("audio.apps").text); }
    @Override int count() { return apps.apps().size(); }
    @Override String idAt(int i) { return apps.apps().get(i).id; }
    @Override float minRowHeight() { return 54 * d; }
    @Override int columns() { return getWidth() > 620 * d ? 2 : 1; }
    @Override void onHold(boolean held) { apps.setHeld(held); }

    @Override String emptyText() {
        DeckTelemetry.Metric m = data.get("audio.apps");
        return m.ok() ? "Ses kullanan uygulama yok" : !"unavailable".equals(m.status) ? "…" : data.offline() ? "veri yok" : "PC'de açık ses çıkışı yok";
    }

    @Override String hint() {
        DeckMixerList.App solo = apps.solo();
        return solo == null ? "basılı tut: yalnız bunu duy" : "yalnız " + solo.name + " · basılı tut: geri al";
    }

    // Satır içi konumlar, satırın sol kenarına göre
    private float barLeft() { return 58 * d; }
    private float barRight() { return list.cellWidth() - 62 * d; }
    private boolean onMute(float x) { return x > barRight() + 10 * d; }
    private boolean onBar(float y) { return y > list.rowHeight() * 0.45f; }

    @Override void onTap(String id, float x, float y) {
        if (onMute(x)) { tick(); host.command(widgetId, "mute:" + id, null); }
        else if (x > barLeft() - 10 * d && onBar(y)) { tick(); onSlide(id, x, true); }
    }

    @Override boolean onLongPress(String id, float x, float y) {
        int i = apps.indexOf(id);
        if (i < 0 || onMute(x)) return false;
        float thumb = barLeft() + (barRight() - barLeft()) * apps.apps().get(i).volume / 100;
        if (onBar(y) && Math.abs(x - thumb) < 24 * d) return false;   // topuzu tutup bekleyen, sürükleyecektir
        tick();
        host.command(widgetId, "solo:" + id, null);
        return true;
    }

    @Override boolean canSlide(String id, float x) { return !onMute(x); }

    @Override void onSlide(String id, float x, boolean last) {
        dragId = id;
        dragValue = Math.max(0, Math.min(1, (x - barLeft()) / (barRight() - barLeft()))) * 100;
        long now = SystemClock.uptimeMillis();
        holdUntil = now + HOLD_MS;
        if (last || now - lastSent >= SEND_MS) {
            lastSent = now;
            host.command(widgetId, "set:" + id, (double) Math.round(dragValue));
        }
        if (last) postInvalidateDelayed(HOLD_MS + 50);   // PC uygulamadıysa eski değere dönsün
        invalidate();
    }

    @Override void drawRow(Canvas c, int i, float left, float t, float right, float b) {
        DeckMixerList.App a = apps.apps().get(i);
        float h = b - t, l = left + barLeft(), r = left + barRight(), cy = t + h * 0.66f, badge = left + 31 * d, mid = t + h / 2;
        if (a.solo || isPressed(i)) {
            rect.set(left + 6 * d, t + 2 * d, right - 6 * d, b - 2 * d);
            fill.setColor(a.solo ? blue & 0x00FFFFFF | 0x33000000 : track);
            c.drawRoundRect(rect, 8 * d, 8 * d, fill);
        }
        boolean held = a.id.equals(dragId) && SystemClock.uptimeMillis() < holdUntil, muted = a.muted && !held;
        float v = held ? dragValue : a.volume;

        fill.setColor(muted ? track : BADGES[(a.id.hashCode() & 0x7FFFFFFF) % BADGES.length]);
        c.drawCircle(badge, mid, 16 * d, fill);
        if ("system".equals(a.id)) drawIcon(c, "app", badge, mid, 18 * d, 0xFFFFFFFF);
        else drawText(c, initial(a.name), badge, mid + 5.5f * d, 16, 0xFFFFFFFF, true, Paint.Align.CENTER, 32 * d);

        drawText(c, a.name, l, t + h * 0.38f, 13, muted ? subtext : text, a.active, Paint.Align.LEFT, (r - l) * 0.72f);
        drawText(c, muted ? "Sessiz" : "%" + Math.round(v), r, t + h * 0.38f, 12, subtext, true, Paint.Align.RIGHT, (r - l) * 0.26f);
        drawBar(c, l, cy, r, 7 * d, v / 100, muted ? subtext : blue);
        fill.setColor(0xFFFFFFFF);
        c.drawCircle(l + (r - l) * v / 100, cy, 7 * d, fill);
        if (a.active) drawBar(c, l, t + h * 0.87f, r, 3 * d, a.level / 100f, green);
        drawIcon(c, muted ? "volumeOff" : "volume", right - 32 * d, mid, 24 * d, muted ? red : blue);
    }

    static String initial(String name) {
        String s = name.trim();
        return s.isEmpty() ? "?" : s.substring(0, s.offsetByCodePoints(0, 1)).toUpperCase(Locale.getDefault());
    }
}
