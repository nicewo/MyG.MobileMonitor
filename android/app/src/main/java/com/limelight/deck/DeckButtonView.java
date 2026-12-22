package com.limelight.deck;

import android.content.Context;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Paint;

/** Tek dokunuşluk düğme: hazır eylem, PC'de tanımlı kısayol ya da mikrofon (durumu PC'den gelir). */
final class DeckButtonView extends DeckTile {
    private final String title, iconId;
    private final int accent;
    private final boolean confirm, mic;
    private final Bitmap image;
    private final DeckTelemetry data;

    /** @param action eylem kimliği; null ise mikrofon düğmesi. */
    DeckButtonView(Context c, String widgetId, String action, String title, DeckShortcuts.Item shortcut, DeckTelemetry data, Host host) {
        super(c, widgetId, host);
        this.data = data;
        mic = action == null;
        DeckCatalog.Action a = mic ? null : DeckCatalog.ACTIONS.get(action);
        image = shortcut == null ? null : shortcut.icon;
        String fallback = mic ? "Mikrofon" : a != null ? a.title : shortcut != null ? shortcut.title : "Kısayol";
        this.title = title.isEmpty() ? fallback : title;
        iconId = shortcut != null ? shortcut.iconId : a != null ? action : "app";
        accent = a != null ? a.color : blue;
        confirm = a != null && a.confirm;
        setContentDescription(this.title);
        setOnClickListener(v -> {
            tick();
            if (confirm) host.confirmCommand(widgetId, "run", this.title);
            else host.command(widgetId, mic ? "toggle" : "run", null);
        });
    }

    @Override protected void onDraw(Canvas c) {
        float w = getWidth(), h = getHeight();
        String icon = iconId, caption = title;
        int color = accent;
        boolean on = isPressed();
        if (mic) {
            DeckTelemetry.Metric m = data.get("mic.muted");
            boolean known = m.ok(), muted = known && m.value > 0;
            icon = muted ? "micOff" : "mic";
            color = !known ? subtext : muted ? red : green;
            if (known) caption = muted ? "Mikrofon kapalı" : "Mikrofon açık";
            on |= muted;
        }
        drawCard(c, on, color);
        float size = Math.min(34 * d, h * 0.4f), cy = h * 0.40f;
        if (image != null) drawBitmap(c, image, w / 2, cy, size);
        else drawIcon(c, icon, w / 2, cy, size, color);
        drawText(c, caption, w / 2, h - 11 * d, 11, text, false, Paint.Align.CENTER, w - 8 * d);
    }
}
