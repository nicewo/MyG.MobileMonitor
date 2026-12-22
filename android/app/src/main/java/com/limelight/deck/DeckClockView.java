package com.limelight.deck;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Paint;

import java.text.SimpleDateFormat;
import java.util.Date;
import java.util.Locale;

/** Tabletin saati ve tarihi. */
final class DeckClockView extends DeckTile {
    DeckClockView(Context c, String widgetId, Host host) {
        super(c, widgetId, host);
        setClickable(false);
        setFocusable(false);
    }

    @Override protected void onDraw(Canvas c) {
        float w = getWidth(), h = getHeight();
        Date now = new Date();
        drawCard(c, false, blue);
        drawText(c, new SimpleDateFormat("HH:mm", Locale.ROOT).format(now), w / 2, h * 0.56f, 32, text, true, Paint.Align.CENTER, w - 12 * d);
        drawText(c, new SimpleDateFormat("d MMMM EEEE", new Locale("tr")).format(now), w / 2, h * 0.84f, 12, subtext, false, Paint.Align.CENTER, w - 12 * d);
    }
}
