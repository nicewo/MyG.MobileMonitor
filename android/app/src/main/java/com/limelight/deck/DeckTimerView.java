package com.limelight.deck;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.os.SystemClock;

import java.util.HashMap;
import java.util.Map;

/** Geri sayım ve kronometre; yalnız tablette çalışır. Dokun: başlat/duraklat, uzun bas: sıfırla. */
final class DeckTimerView extends DeckTile {
    /** Ekran döndüğünde ya da sayfa değiştiğinde sürsün diye karodan bağımsız tutulur. */
    static final class State {
        long elapsed, startedAt = -1;
        final long total;   // 0: kronometre
        boolean rung;
        State(long total) { this.total = total; }

        boolean running() { return startedAt >= 0; }
        long now(long clock) { return elapsed + (running() ? clock - startedAt : 0); }
        boolean finished(long clock) { return total > 0 && now(clock) >= total; }

        void toggle(long clock) {
            if (finished(clock)) { reset(); return; }
            if (running()) { elapsed = now(clock); startedAt = -1; } else startedAt = clock;
        }

        void reset() { elapsed = 0; startedAt = -1; rung = false; }
    }

    private static final Map<String, State> STATES = new HashMap<>();

    /** Yeni biten geri sayım varsa bir kez true döner (sesli uyarı için). */
    static boolean takeFinished() {
        boolean any = false;
        long now = SystemClock.elapsedRealtime();
        for (State s : STATES.values()) if (s.running() && !s.rung && s.finished(now)) { s.rung = true; any = true; }
        return any;
    }

    private final State state;
    private final String title;

    /** @param minutes 0: kronometre */
    DeckTimerView(Context c, String pcUuid, String widgetId, String title, int minutes, Host host) {
        super(c, widgetId, host);
        long total = minutes * 60_000L;
        String key = pcUuid + "/" + widgetId;
        State s = STATES.get(key);
        if (s == null || s.total != total) { s = new State(total); STATES.put(key, s); }
        state = s;
        this.title = title.isEmpty() ? minutes == 0 ? "Kronometre" : "Geri sayım" : title;
        setContentDescription(this.title);
        setOnClickListener(v -> { tick(); state.toggle(SystemClock.elapsedRealtime()); invalidate(); });
        setOnLongClickListener(v -> { state.reset(); invalidate(); return true; });
    }

    @Override protected void onDraw(Canvas c) {
        float w = getWidth(), h = getHeight(), pad = 12 * d;
        long now = SystemClock.elapsedRealtime(), t = state.now(now);
        boolean done = state.finished(now), countdown = state.total > 0;
        int accent = done ? orange : state.running() ? green : blue;
        drawCard(c, done || isPressed(), accent);
        drawText(c, title, pad, pad + 12 * d, 12, subtext, false, Paint.Align.LEFT, w - 2 * pad - 24 * d);
        drawIcon(c, countdown ? "timer" : "stopwatch", w - pad - 8 * d, pad + 8 * d, 18 * d, accent);
        // Geri sayım yukarı yuvarlanır: 5:00 ile başlar, 0:00'da biter
        double seconds = countdown ? Math.ceil(Math.max(0, state.total - t) / 1000.0) : Math.floor(t / 1000.0);
        drawText(c, done ? "Süre doldu" : DeckMediaView.time(seconds), pad, h * 0.66f, done ? 18 : 24, done ? orange : text, true, Paint.Align.LEFT, w - 2 * pad);
        if (countdown) drawBar(c, pad, h - 12 * d, w - pad, 4 * d, Math.min(1, (float) t / state.total), accent);
        else drawText(c, state.running() ? "çalışıyor" : t > 0 ? "duraklatıldı" : "dokun: başlat", pad, h - 10 * d, 11, subtext, false, Paint.Align.LEFT, w - 2 * pad);
    }
}
