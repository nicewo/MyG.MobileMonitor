package com.limelight.deck;

import android.annotation.SuppressLint;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.view.GestureDetector;
import android.view.MotionEvent;
import android.widget.Toast;

import org.json.JSONArray;
import org.json.JSONObject;

import java.util.ArrayList;
import java.util.List;

/** PC'de son kopyalananlar. Dokun: PC'de öndeki pencereye yapıştır. Basılı tut: bu cihazın panosuna al. */
@SuppressLint("ViewConstructor")
final class DeckClipboardView extends DeckTile {
    /** Yalnız bellekte; bağlantı kopunca silinir, önbelleğe yazılmaz. */
    static final class Items {
        static final class Item {
            final long id; final String text; final boolean truncated;
            Item(long id, String text, boolean truncated) { this.id = id; this.text = text; this.truncated = truncated; }
        }
        final List<Item> list = new ArrayList<>();
        boolean loaded;

        void apply(JSONObject payload) {
            clear();
            loaded = true;
            JSONArray arr = payload.optJSONArray("items");
            for (int i = 0; arr != null && i < arr.length(); i++) {
                JSONObject o = arr.optJSONObject(i);
                if (o != null) list.add(new Item(o.optLong("id"), o.optString("text"), o.optBoolean("truncated")));
            }
        }

        void clear() { list.clear(); loaded = false; }
    }

    private final Items items;
    private final String title;
    private final GestureDetector gestures;
    private int pressed = -1;

    DeckClipboardView(Context c, String widgetId, String title, Items items, Host host) {
        super(c, widgetId, host);
        this.items = items;
        this.title = title.isEmpty() ? "PC'de son kopyalananlar" : title;
        setContentDescription(this.title);
        gestures = new GestureDetector(c, new GestureDetector.SimpleOnGestureListener() {
            @Override public boolean onDown(MotionEvent e) { return true; }
            @Override public void onShowPress(MotionEvent e) { pressed = indexAt(e); invalidate(); }
            @Override public boolean onSingleTapUp(MotionEvent e) {
                int i = indexAt(e);
                if (i < 0) return false;
                tick();
                host.command(widgetId, "paste", (double) items.list.get(i).id);
                return true;
            }
            @Override public void onLongPress(MotionEvent e) {
                int i = indexAt(e);
                if (i < 0) return;
                tick();
                Items.Item it = items.list.get(i);
                ((ClipboardManager) c.getSystemService(Context.CLIPBOARD_SERVICE)).setPrimaryClip(ClipData.newPlainText("MyG", it.text));
                Toast.makeText(c, it.truncated ? "İlk 4000 karakter bu cihaza kopyalandı" : "Bu cihaza kopyalandı", Toast.LENGTH_SHORT).show();
            }
        });
    }

    private float top() { return 34 * d; }
    private int columns() { return getWidth() > 620 * d ? 2 : 1; }
    private int rows() { return Math.max(1, (int) ((getHeight() - top() - 6 * d) / (44 * d))); }
    private float rowHeight() { return (getHeight() - top() - 6 * d) / rows(); }

    private int indexAt(MotionEvent e) {
        if (e.getY() < top()) return -1;
        int row = (int) ((e.getY() - top()) / rowHeight()), col = Math.min(columns() - 1, (int) (e.getX() / (getWidth() / (float) columns())));
        int i = col * rows() + row;
        return row < rows() && i >= 0 && i < items.list.size() ? i : -1;
    }

    @SuppressLint("ClickableViewAccessibility")
    @Override public boolean onTouchEvent(MotionEvent e) {
        int a = e.getActionMasked();
        if ((a == MotionEvent.ACTION_UP || a == MotionEvent.ACTION_CANCEL) && pressed >= 0) { pressed = -1; postInvalidateDelayed(120); }
        return gestures.onTouchEvent(e) || a != MotionEvent.ACTION_DOWN;
    }

    @Override protected void onDraw(Canvas c) {
        float w = getWidth(), pad = 14 * d;
        drawCard(c, false, blue);
        drawIcon(c, "clipboard", pad + 8 * d, 20 * d, 17 * d, blue);
        drawText(c, title, pad + 24 * d, 24 * d, 12, subtext, false, Paint.Align.LEFT, w * 0.55f);
        if (items.list.isEmpty()) {
            drawText(c, items.loaded ? "Henüz bir şey kopyalanmadı" : "…", w / 2, getHeight() / 2f + 10 * d, 14, subtext, false, Paint.Align.CENTER, w - 2 * pad);
            return;
        }
        drawText(c, "dokun: yapıştır · basılı tut: buraya al", w - pad, 24 * d, 10, subtext, false, Paint.Align.RIGHT, w * 0.4f);
        int cols = columns(), rows = rows();
        float rh = rowHeight(), cw = w / cols;
        for (int i = 0; i < Math.min(items.list.size(), cols * rows); i++) {
            float x = i / rows * cw, y = top() + i % rows * rh;
            rect.set(x + 8 * d, y + 2 * d, x + cw - 8 * d, y + rh - 2 * d);
            fill.setColor(i == pressed ? track : color(com.limelight.R.color.myg_surface_elevated));
            c.drawRoundRect(rect, 7 * d, 7 * d, fill);
            String s = items.list.get(i).text;
            s = (s.length() > 300 ? s.substring(0, 300) : s).trim().replaceAll("\\s+", " ");
            drawText(c, s, x + 18 * d, y + rh / 2 + 5 * d, 14, text, false, Paint.Align.LEFT, cw - 36 * d);
        }
    }
}
