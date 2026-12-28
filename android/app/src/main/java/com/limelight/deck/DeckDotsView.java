package com.limelight.deck;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.view.View;

import androidx.core.content.ContextCompat;

import com.limelight.R;

/** Çubuk gizliyken üstteki sayfa göstergesi. Noktalar üst 10 dp içinde kalır; dokunma alanı daha büyüktür. */
final class DeckDotsView extends View {
    private static final float DOT = 4, ACTIVE = 14, GAP = 5;
    private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final float d;
    private int count = 1, active;

    DeckDotsView(Context c) {
        super(c);
        d = c.getResources().getDisplayMetrics().density;
        setContentDescription("Deck menüsü");
    }

    void set(int count, int active) {
        this.count = Math.max(1, count);
        this.active = active;
        requestLayout();
        invalidate();
    }

    private float dotsWidth() { return ((count - 1) * (DOT + GAP) + ACTIVE) * d; }

    @Override protected void onMeasure(int w, int h) {
        setMeasuredDimension(Math.round(Math.max(72 * d, dotsWidth() + 24 * d)), Math.round(24 * d));
    }

    @Override protected void onDraw(Canvas c) {
        float x = (getWidth() - dotsWidth()) / 2, r = DOT / 2 * d;
        for (int i = 0; i < count; i++) {
            float w = (i == active ? ACTIVE : DOT) * d;
            paint.setColor(ContextCompat.getColor(getContext(), i == active ? R.color.myg_blue : R.color.myg_subtext));
            paint.setAlpha(i == active ? 0xB0 : 0x80);
            c.drawRoundRect(x, 4 * d, x + w, (4 + DOT) * d, r, r, paint);
            x += w + GAP * d;
        }
    }
}
