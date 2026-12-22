package com.limelight.deck;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.RectF;
import android.graphics.Typeface;
import android.view.HapticFeedbackConstants;
import android.view.View;

import androidx.core.content.ContextCompat;
import androidx.core.graphics.PathParser;

import com.limelight.R;

import java.util.HashMap;
import java.util.Map;

/** Dokunmatik Deck karolarının ortak zemini: kart, simge ve metin çizimi. */
abstract class DeckTile extends View {
    /** Karonun ekranla konuştuğu yer. */
    interface Host {
        /** PC'ye komut gönderir. {@code value} yalnız düzey ayarında doludur. */
        void command(String widgetId, String command, Double value);
        /** Onay sorar; kabul edilirse komutu onaylı gönderir. */
        void confirmCommand(String widgetId, String command, String title);
    }

    private static final Map<String, Path> PATHS = new HashMap<>();

    final String widgetId;
    final Host host;
    final float d;
    final int text, subtext, blue, orange, red, green, track;
    final RectF rect = new RectF();
    private final Paint card = new Paint(Paint.ANTI_ALIAS_FLAG), border = new Paint(Paint.ANTI_ALIAS_FLAG);
    final Paint fill = new Paint(Paint.ANTI_ALIAS_FLAG), label = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Paint bitmapPaint = new Paint(Paint.ANTI_ALIAS_FLAG | Paint.FILTER_BITMAP_FLAG);
    private final int cardColor, cardPressed;

    DeckTile(Context c, String widgetId, Host host) {
        super(c);
        this.widgetId = widgetId;
        this.host = host;
        d = c.getResources().getDisplayMetrics().density;
        text = color(R.color.myg_text);
        subtext = color(R.color.myg_subtext);
        blue = color(R.color.myg_blue);
        orange = color(R.color.myg_orange);
        red = color(R.color.myg_red);
        green = color(R.color.myg_green);
        track = color(R.color.myg_card_border);
        cardColor = color(R.color.myg_card);
        cardPressed = color(R.color.myg_card_pressed);
        border.setStyle(Paint.Style.STROKE);
        setClickable(true);
        setFocusable(true);
    }

    final int color(int res) { return ContextCompat.getColor(getContext(), res); }

    final void drawCard(Canvas c, boolean highlight, int accent) {
        float s = highlight ? 1.5f * d : d;
        rect.set(s / 2, s / 2, getWidth() - s / 2, getHeight() - s / 2);
        card.setColor(highlight ? cardPressed : cardColor);
        border.setStrokeWidth(s);
        border.setColor(highlight ? accent : track);
        c.drawRoundRect(rect, 10 * d, 10 * d, card);
        c.drawRoundRect(rect, 10 * d, 10 * d, border);
    }

    static Path icon(String id) {
        Path p = PATHS.get(id);
        if (p == null) {
            String data = DeckCatalog.ICONS.get(id);
            p = PathParser.createPathFromPathData(data != null ? data : DeckCatalog.ICONS.get("app"));
            PATHS.put(id, p);
        }
        return p;
    }

    final void drawIcon(Canvas c, String id, float cx, float cy, float size, int color) {
        fill.setColor(color);
        c.save();
        c.translate(cx - size / 2, cy - size / 2);
        c.scale(size / 24f, size / 24f);
        c.drawPath(icon(id), fill);
        c.restore();
    }

    final void drawBitmap(Canvas c, Bitmap b, float cx, float cy, float size) {
        rect.set(cx - size / 2, cy - size / 2, cx + size / 2, cy + size / 2);
        c.drawBitmap(b, null, rect, bitmapPaint);
    }

    final void drawText(Canvas c, String s, float x, float baseline, float sizeDp, int color, boolean bold, Paint.Align align, float max) {
        label.setTextSize(sizeDp * d);
        label.setColor(color);
        label.setTypeface(bold ? Typeface.DEFAULT_BOLD : Typeface.DEFAULT);
        label.setTextAlign(align);
        c.drawText(DeckWidgetView.ellipsize(s, label, max), x, baseline, label);
    }

    final void drawBar(Canvas c, float l, float cy, float r, float height, float fraction, int color) {
        rect.set(l, cy - height / 2, r, cy + height / 2);
        fill.setColor(track);
        c.drawRoundRect(rect, height / 2, height / 2, fill);
        if (fraction <= 0) return;
        rect.right = l + Math.max(height, (r - l) * Math.min(1, fraction));
        fill.setColor(color);
        c.drawRoundRect(rect, height / 2, height / 2, fill);
    }

    final void tick() { performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY); }

    @Override protected void drawableStateChanged() { super.drawableStateChanged(); invalidate(); }
}
