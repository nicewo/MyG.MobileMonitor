package com.limelight.deck;

import android.annotation.SuppressLint;
import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.os.SystemClock;
import android.view.MotionEvent;
import android.view.ViewConfiguration;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.util.ArrayList;
import java.util.List;

/** PC'de ses kullanan uygulamalar: her biri ayrı kaydırıcı, simgeye dokununca o uygulama susar. */
@SuppressLint("ViewConstructor")
final class DeckMixerView extends DeckTile {
    private static final class App {
        String id, name; int volume; boolean muted;
    }
    private static final long SEND_MS = 150, HOLD_MS = 1_800;

    private final DeckTelemetry data;
    private final String title;
    private final int slop;
    private String parsed = "";
    private final List<App> apps = new ArrayList<>();
    private String dragId;
    private float dragValue, downX;
    private long holdUntil, lastSent;
    private boolean dragging, onIcon;

    DeckMixerView(Context c, String widgetId, String title, DeckTelemetry data, Host host) {
        super(c, widgetId, host);
        this.data = data;
        this.title = title.isEmpty() ? "Uygulama sesleri" : title;
        slop = ViewConfiguration.get(c).getScaledTouchSlop();
        setContentDescription(this.title);
    }

    private void parse() {
        String json = data.get("audio.apps").text;
        if (json.equals(parsed)) return;
        parsed = json;
        apps.clear();
        try {
            JSONArray arr = json.isEmpty() ? new JSONArray() : new JSONArray(json);
            for (int i = 0; i < arr.length(); i++) {
                JSONObject o = arr.getJSONObject(i);
                App a = new App();
                a.id = o.getString("id"); a.name = o.getString("name"); a.volume = o.getInt("volume"); a.muted = o.getBoolean("muted");
                apps.add(a);
            }
        } catch (JSONException e) { apps.clear(); }
    }

    private float top() { return 34 * d; }
    private int columns() { return getWidth() > 620 * d ? 2 : 1; }
    private int rows() { return Math.max(1, (int) ((getHeight() - top() - 6 * d) / (50 * d))); }
    private float rowHeight() { return (getHeight() - top() - 6 * d) / rows(); }
    private float cellWidth() { return getWidth() / (float) columns(); }

    private int indexAt(float x, float y) {
        if (y < top()) return -1;
        int row = Math.min(rows() - 1, (int) ((y - top()) / rowHeight())), i = Math.min(columns() - 1, (int) (x / cellWidth())) * rows() + row;
        return i < apps.size() ? i : -1;
    }

    private float barLeft(int i) { return i / rows() * cellWidth() + 52 * d; }
    private float barRight(int i) { return (i / rows() + 1) * cellWidth() - 20 * d; }

    @SuppressLint("ClickableViewAccessibility")
    @Override public boolean onTouchEvent(MotionEvent e) {
        switch (e.getActionMasked()) {
            case MotionEvent.ACTION_DOWN: {
                int i = indexAt(e.getX(), e.getY());
                if (i < 0) return false;
                dragId = apps.get(i).id;
                dragValue = apps.get(i).volume;
                downX = e.getX();
                onIcon = downX < barLeft(i) - 8 * d;
                dragging = false;
                return true;
            }
            case MotionEvent.ACTION_MOVE:
                if (onIcon) return true;
                if (!dragging && Math.abs(e.getX() - downX) > slop) { dragging = true; getParent().requestDisallowInterceptTouchEvent(true); }
                if (dragging) set(e.getX(), false);
                return true;
            case MotionEvent.ACTION_UP:
                tick();
                if (onIcon) host.command(widgetId, "mute:" + dragId, null); else set(e.getX(), true);
                return true;
            default:
                return true;
        }
    }

    private void set(float x, boolean last) {
        int i = -1;
        for (int k = 0; k < apps.size(); k++) if (apps.get(k).id.equals(dragId)) i = k;
        if (i < 0) return;
        dragValue = Math.max(0, Math.min(1, (x - barLeft(i)) / (barRight(i) - barLeft(i)))) * 100;
        long now = SystemClock.uptimeMillis();
        holdUntil = now + HOLD_MS;
        if (last || now - lastSent >= SEND_MS) {
            lastSent = now;
            host.command(widgetId, "set:" + dragId, (double) Math.round(dragValue));
        }
        invalidate();
    }

    @Override protected void onDraw(Canvas c) {
        parse();
        float w = getWidth(), pad = 14 * d;
        drawCard(c, false, blue);
        drawIcon(c, "mixer", pad + 8 * d, 20 * d, 17 * d, blue);
        drawText(c, title, pad + 24 * d, 24 * d, 12, subtext, false, Paint.Align.LEFT, w * 0.6f);
        if (apps.isEmpty()) {
            drawText(c, data.get("audio.apps").ok() ? "Ses kullanan uygulama yok" : "…", w / 2, getHeight() / 2f + 10 * d, 14, subtext, false, Paint.Align.CENTER, w - 2 * pad);
            return;
        }
        for (int i = 0; i < Math.min(apps.size(), columns() * rows()); i++) {
            App a = apps.get(i);
            float y = top() + i % rows() * rowHeight(), l = barLeft(i), r = barRight(i), cy = y + rowHeight() * 0.72f;
            boolean held = a.id.equals(dragId) && SystemClock.uptimeMillis() < holdUntil, muted = a.muted && !held;
            float v = held ? dragValue : a.volume;
            drawIcon(c, muted ? "volumeOff" : "volume", l - 26 * d, y + rowHeight() * 0.55f, 22 * d, muted ? red : blue);
            drawText(c, a.name, l, y + rowHeight() * 0.42f, 13, text, false, Paint.Align.LEFT, (r - l) * 0.75f);
            drawText(c, muted ? "Sessiz" : "%" + Math.round(v), r, y + rowHeight() * 0.42f, 12, subtext, true, Paint.Align.RIGHT, (r - l) * 0.25f);
            drawBar(c, l, cy, r, 7 * d, v / 100, muted ? subtext : blue);
            fill.setColor(0xFFFFFFFF);
            c.drawCircle(l + (r - l) * v / 100, cy, 7 * d, fill);
        }
    }
}
