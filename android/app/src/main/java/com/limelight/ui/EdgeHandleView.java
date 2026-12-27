package com.limelight.ui;

import android.content.SharedPreferences;
import android.content.res.Configuration;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.Rect;
import android.os.Build;
import android.view.Gravity;
import android.view.HapticFeedbackConstants;
import android.view.InputDevice;
import android.view.MotionEvent;
import android.view.View;
import android.view.ViewConfiguration;
import android.widget.FrameLayout;

import java.util.Collections;

/**
 * Kenara yapışık ince tutamak. Dokununca ya da içeri kaydırınca {@code onOpen} çağrılır; basılı tutunca taşınır ve bırakılınca
 * en yakın kenara yapışır. Görünen çizgi ince, dokunma alanı 24 x 72 dp'dir; bu alandaki dokunuşlar alttaki ekrana geçmez.
 */
public final class EdgeHandleView extends View {
    private static final int TOUCH_W = 24, TOUCH_H = 72, BAR_W = 5, BAR_H = 56, RADIUS = 5;
    private static final int COLOR = 0x73A0A6AD, COLOR_HELD = 0xCCA0A6AD;   // %45 ve %80 opak gri

    private final float d;
    private final int slop;
    private final Paint paint = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final SharedPreferences prefs;
    private final Runnable onOpen;
    private final Runnable longPress = this::grab;
    private EdgeHandlePosition position = EdgeHandlePosition.DEFAULT;
    private boolean held, decided;
    private float downX, downY, startX, startY;

    /** @param host tutamağın kenarına yapışacağı, ekranı kaplayan alan; görünüm buraya eklenir */
    public EdgeHandleView(FrameLayout host, SharedPreferences prefs, Runnable onOpen) {
        super(host.getContext());
        this.prefs = prefs;
        this.onOpen = onOpen;
        d = getResources().getDisplayMetrics().density;
        slop = ViewConfiguration.get(getContext()).getScaledTouchSlop();
        setClickable(true);
        setFocusable(false);
        host.addView(this, new FrameLayout.LayoutParams(Math.round(TOUCH_W * d), Math.round(TOUCH_H * d), Gravity.TOP | Gravity.LEFT));
        host.addOnLayoutChangeListener((v, l, t, r, b, ol, ot, or, ob) -> place());
    }

    public boolean isOnRight() { return position.right; }

    private int areaWidth() {
        View p = (View) getParent();
        return p.getWidth() - p.getPaddingLeft() - p.getPaddingRight();
    }

    private int areaHeight() {
        View p = (View) getParent();
        return p.getHeight() - p.getPaddingTop() - p.getPaddingBottom();
    }

    private String key() {
        return EdgeHandlePosition.key(getResources().getConfiguration().orientation == Configuration.ORIENTATION_PORTRAIT);
    }

    private void place() {
        if (held || getParent() == null || getWidth() == 0) return;
        position = EdgeHandlePosition.decode(prefs.getString(key(), null));
        setTranslationX(position.x(areaWidth(), getWidth()));
        setTranslationY(position.y(areaHeight(), getHeight()));
        // Sistemin geri hareketi yalnız bu alanda devre dışı kalır
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q)
            setSystemGestureExclusionRects(Collections.singletonList(new Rect(0, 0, getWidth(), getHeight())));
        invalidate();
    }

    @Override
    protected void onDraw(Canvas c) {
        float w = BAR_W * d, r = RADIUS * d, top = (getHeight() - BAR_H * d) / 2, bottom = top + BAR_H * d;
        paint.setColor(held ? COLOR_HELD : COLOR);
        c.save();
        c.clipRect(0, 0, getWidth(), getHeight());   // dış köşeler görünümün dışında kalır: yalnız iç köşeler yuvarlak
        if (position.right) c.drawRoundRect(getWidth() - w, top, getWidth() + r, bottom, r, r, paint);
        else c.drawRoundRect(-r, top, w, bottom, r, r, paint);
        c.restore();
    }

    private void grab() {
        held = true;
        decided = true;
        startX = getTranslationX();
        startY = getTranslationY();
        setPivotX(position.right ? getWidth() : 0);
        setPivotY(getHeight() / 2f);
        animate().scaleX(1.5f).scaleY(1.15f).setDuration(120);
        performHapticFeedback(HapticFeedbackConstants.LONG_PRESS);
        invalidate();
    }

    private void drop() {
        position = EdgeHandlePosition.snap(getTranslationX(), getTranslationY(), areaWidth(), areaHeight(), getWidth(), getHeight());
        prefs.edit().putString(key(), position.encode()).apply();
        held = false;
        animate().scaleX(1).scaleY(1).setDuration(120);
        place();
    }

    @Override
    public boolean onTouchEvent(MotionEvent e) {
        switch (e.getActionMasked()) {
            case MotionEvent.ACTION_DOWN:
                downX = e.getRawX();
                downY = e.getRawY();
                decided = false;
                postDelayed(longPress, ViewConfiguration.getLongPressTimeout());
                return true;
            case MotionEvent.ACTION_MOVE:
                float dx = e.getRawX() - downX, dy = e.getRawY() - downY;
                if (held) {
                    setTranslationX(Math.max(0, Math.min(startX + dx, areaWidth() - getWidth())));
                    setTranslationY(Math.max(0, Math.min(startY + dy, areaHeight() - getHeight())));
                } else if (!decided && Math.hypot(dx, dy) > slop) {
                    decided = true;
                    removeCallbacks(longPress);
                    if (position.isInward(dx, dy)) onOpen.run();
                }
                return true;
            case MotionEvent.ACTION_UP:
            case MotionEvent.ACTION_CANCEL:
                removeCallbacks(longPress);
                if (held) drop();
                else if (!decided && e.getActionMasked() == MotionEvent.ACTION_UP) performClick();
                decided = true;
                return true;
            default:
                return true;
        }
    }

    @Override
    public boolean performClick() {
        super.performClick();
        onOpen.run();
        return true;
    }

    /** Fare tıklaması dokunuşun yanında ayrı bir olay da üretir; o da alttaki ekrana geçmemeli. */
    @Override
    public boolean dispatchGenericMotionEvent(MotionEvent e) {
        return super.dispatchGenericMotionEvent(e) || e.isFromSource(InputDevice.SOURCE_CLASS_POINTER);
    }

    @Override
    protected void onDetachedFromWindow() {
        removeCallbacks(longPress);
        super.onDetachedFromWindow();
    }
}
