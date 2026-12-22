package com.limelight.deck;

import android.annotation.SuppressLint;
import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.view.MotionEvent;

import java.util.Locale;

/** PC'de çalan medya: başlık, sanatçı, ilerleme ve önceki / oynat / sonraki. */
@SuppressLint("ViewConstructor")
final class DeckMediaView extends DeckTile {
    private static final String[] COMMANDS = {"previous", "playPause", "next"};
    private final DeckTelemetry data;
    private int pressed = -1;

    DeckMediaView(Context c, String widgetId, DeckTelemetry data, Host host) {
        super(c, widgetId, host);
        this.data = data;
        setContentDescription("Çalan medya");
    }

    private float step() { return Math.min(52 * d, getWidth() * 0.16f); }
    private float buttonX(int i) { return getWidth() - 12 * d - step() * (2.5f - i); }

    @Override public boolean onTouchEvent(MotionEvent e) {
        switch (e.getActionMasked()) {
            case MotionEvent.ACTION_DOWN:
                pressed = -1;
                for (int i = 0; i < 3; i++) if (Math.abs(e.getX() - buttonX(i)) <= step() / 2) pressed = i;
                invalidate();
                return pressed >= 0;
            case MotionEvent.ACTION_UP:
                if (pressed >= 0) { tick(); host.command(widgetId, COMMANDS[pressed], null); }
                pressed = -1;
                invalidate();
                return true;
            case MotionEvent.ACTION_CANCEL:
                pressed = -1;
                invalidate();
                return true;
            default: return true;
        }
    }

    @Override protected void onDraw(Canvas c) {
        float w = getWidth(), h = getHeight(), pad = 14 * d;
        drawCard(c, false, blue);
        DeckTelemetry.Metric state = data.get("media.playing");
        boolean has = state.ok(), playing = has && state.value > 0;
        String title = has ? data.get("media.title").text : "", artist = has ? data.get("media.artist").text : "";
        if (title.isEmpty()) title = has ? "Bilinmeyen parça" : "Çalan medya yok";
        float textMax = buttonX(0) - step() / 2 - pad - 8 * d, mid = h * 0.42f;
        drawText(c, title, pad, artist.isEmpty() ? mid + 5 * d : mid - 2 * d, 15, has ? text : subtext, true, Paint.Align.LEFT, textMax);
        if (!artist.isEmpty()) drawText(c, artist, pad, mid + 16 * d, 12, subtext, false, Paint.Align.LEFT, textMax);

        String[] icons = {"previous", playing ? "pause" : "play", "next"};
        for (int i = 0; i < 3; i++) {
            float x = buttonX(i);
            if (i == 1 || pressed == i) {
                fill.setColor(i == 1 ? blue : track);
                c.drawCircle(x, mid, 20 * d, fill);
            }
            drawIcon(c, icons[i], x, mid, 26 * d, i == 1 ? 0xFFFFFFFF : text);
        }
        DeckTelemetry.Metric pos = data.get("media.position"), dur = data.get("media.duration");
        if (has && pos.ok() && dur.ok() && dur.value > 0) {
            float y = h - 13 * d, side = 40 * d;
            drawText(c, time(pos.value), pad, y + 4 * d, 10, subtext, false, Paint.Align.LEFT, side);
            drawText(c, time(dur.value), w - pad, y + 4 * d, 10, subtext, false, Paint.Align.RIGHT, side);
            drawBar(c, pad + side, y, w - pad - side, 3 * d, (float) (pos.value / dur.value), blue);
        }
    }

    static String time(double seconds) {
        long s = Math.max(0, Math.round(seconds));
        return s >= 3600 ? String.format(Locale.ROOT, "%d:%02d:%02d", s / 3600, s / 60 % 60, s % 60) : String.format(Locale.ROOT, "%d:%02d", s / 60, s % 60);
    }
}
