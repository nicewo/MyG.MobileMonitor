package com.limelight.deck;

import android.annotation.SuppressLint;
import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.os.SystemClock;
import android.view.MotionEvent;
import android.view.ViewConfiguration;

/** Ses düzeyi ya da ekran parlaklığı kaydırıcısı. Sesin simgesine dokunmak sessize alır. */
@SuppressLint("ViewConstructor")
final class DeckSliderView extends DeckTile {
    private static final long SEND_MS = 150, HOLD_MS = 1_800;
    private final DeckTelemetry data;
    private final boolean volume;
    private final String title, metric;
    private final int slop;
    private Float local;          // sürüklerken ve PC'nin yeni değeri gelene kadar gösterilen değer
    private long holdUntil, lastSent;
    private float downX;
    private boolean onIcon, dragging;

    DeckSliderView(Context c, String widgetId, String type, String title, DeckTelemetry data, Host host) {
        super(c, widgetId, host);
        this.data = data;
        volume = "volume".equals(type);
        metric = volume ? "audio.volume" : "display.brightness";
        this.title = title.isEmpty() ? volume ? "Ses" : "Parlaklık" : title;
        slop = ViewConfiguration.get(c).getScaledTouchSlop();
        setContentDescription(this.title);
    }

    private float left() { return 58 * d; }
    private float right() { return getWidth() - 18 * d; }

    private boolean available() { return data.get(metric).ok(); }

    @Override public boolean onTouchEvent(MotionEvent e) {
        if (!available()) return false;
        switch (e.getActionMasked()) {
            case MotionEvent.ACTION_DOWN:
                downX = e.getX();
                onIcon = volume && downX < left() - 6 * d;
                dragging = false;
                return true;
            case MotionEvent.ACTION_MOVE:
                if (onIcon) return true;
                if (!dragging && Math.abs(e.getX() - downX) > slop) {
                    dragging = true;
                    getParent().requestDisallowInterceptTouchEvent(true);   // yatay sürükleme sayfayı kaydırmasın
                }
                if (dragging) set(e.getX(), false);
                return true;
            case MotionEvent.ACTION_UP:
                tick();
                if (onIcon) host.command(widgetId, "mute", null);
                else set(e.getX(), true);
                return true;
            default:
                return true;
        }
    }

    private void set(float x, boolean last) {
        local = Math.max(0, Math.min(1, (x - left()) / (right() - left()))) * 100;
        long now = SystemClock.uptimeMillis();
        holdUntil = now + HOLD_MS;
        if (last || now - lastSent >= SEND_MS) {
            lastSent = now;
            host.command(widgetId, "set", (double) Math.round(local));
        }
        invalidate();
    }

    @Override protected void onDraw(Canvas c) {
        float h = getHeight(), cy = h * 0.60f;
        drawCard(c, false, blue);
        boolean ok = available();
        if (local != null && SystemClock.uptimeMillis() > holdUntil) local = null;
        float v = local != null ? local : ok ? data.get(metric).value.floatValue() : 0;
        DeckTelemetry.Metric m = data.get("audio.muted");
        boolean muted = volume && local == null && m.ok() && m.value > 0;
        int accent = volume ? muted ? red : blue : orange;
        drawIcon(c, volume ? muted ? "volumeOff" : "volume" : "brightness", 31 * d, h / 2, 26 * d, ok ? accent : subtext);
        drawText(c, title, left(), h * 0.36f, 12, subtext, false, Paint.Align.LEFT, getWidth() * 0.5f);
        String value = !ok ? "unavailable".equals(data.get(metric).status) ? "desteklenmiyor" : "…" : muted ? "Sessiz" : "%" + Math.round(v);
        drawText(c, value, right(), h * 0.36f, 13, ok ? text : subtext, ok, Paint.Align.RIGHT, getWidth() * 0.45f);
        drawBar(c, left(), cy, right(), 10 * d, ok ? v / 100 : 0, muted ? subtext : accent);
        if (ok) {
            fill.setColor(0xFFFFFFFF);
            c.drawCircle(left() + (right() - left()) * v / 100, cy, 9 * d, fill);
        }
    }
}
