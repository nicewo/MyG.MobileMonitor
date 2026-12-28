package com.limelight.deck;

import android.annotation.SuppressLint;
import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.view.MotionEvent;
import android.view.VelocityTracker;
import android.view.ViewConfiguration;
import android.widget.OverScroller;

/** Başlığı ve kaydırılabilir satırları olan karo. Parmağın ilk yönü listeyi mi kaydırıcıyı mı oynatacağını belirler. */
abstract class DeckListTile extends DeckTile {
    private static final int NONE = 0, PRESS = 1, SLIDE = 2, SCROLL = 3;

    final DeckListLayout list = new DeckListLayout();
    private final String title, icon;
    private final int slop;
    private final OverScroller scroller;
    private final Runnable longPress = this::onHeld;
    private VelocityTracker velocity;
    private int mode = NONE, pressed = -1;
    private String pressedId;
    private float downX, downY, lastY;

    DeckListTile(Context c, String widgetId, String title, String icon, Host host) {
        super(c, widgetId, host);
        this.title = title;
        this.icon = icon;
        slop = ViewConfiguration.get(c).getScaledTouchSlop();
        scroller = new OverScroller(c);
        setContentDescription(title);
    }

    /** Son veriyi okur. */
    abstract void refresh();
    abstract int count();
    abstract String idAt(int i);
    abstract float minRowHeight();
    int columns() { return 1; }
    abstract void drawRow(Canvas c, int i, float l, float t, float r, float b);
    /** Liste boşken ortadaki yazı. */
    abstract String emptyText();
    boolean emptyIsError() { return false; }
    /** Başlığın yerine geçen uyarı ya da null. */
    String notice() { return null; }
    /** Başlığın sağındaki kısa açıklama. */
    String hint() { return ""; }

    /** @param x satırın sol kenarına göre, {@code y} üst kenarına göre */
    abstract void onTap(String id, float x, float y);
    /** @return false: basılı tutmanın burada anlamı yok, parmak hareketi beklenir */
    boolean onLongPress(String id, float x, float y) { return false; }
    /** @return true: yatay sürükleme bu satırın kaydırıcısını oynatır */
    boolean canSlide(String id, float x) { return false; }
    void onSlide(String id, float x, boolean last) { }
    /** Parmak listenin üstündeyken satırların sırası değişmemeli. */
    void onHold(boolean held) { }

    final float top() { return 34 * d; }
    final boolean isPressed(int i) { return mode == PRESS && i == pressed; }

    private void layoutRows() { list.set(getWidth(), getHeight() - top() - 6 * d, minRowHeight(), columns(), count()); }

    private void holdParent(boolean on) { if (getParent() != null) getParent().requestDisallowInterceptTouchEvent(on); }

    @SuppressLint("ClickableViewAccessibility")
    @Override public boolean onTouchEvent(MotionEvent e) {
        if (velocity != null) velocity.addMovement(e);
        switch (e.getActionMasked()) {
            case MotionEvent.ACTION_DOWN: {
                layoutRows();
                pressed = list.indexAt(e.getX(), e.getY() - top());
                if (pressed < 0) return false;
                pressedId = idAt(pressed);
                downX = e.getX();
                downY = lastY = e.getY();
                velocity = VelocityTracker.obtain();
                velocity.addMovement(e);
                mode = scroller.isFinished() ? PRESS : SCROLL;   // akan listeyi durduran dokunuş satıra basmaz
                scroller.abortAnimation();
                if (list.maxScroll() > 0) holdParent(true);
                if (mode == PRESS) postDelayed(longPress, ViewConfiguration.getLongPressTimeout());
                onHold(true);
                invalidate();
                return true;
            }
            case MotionEvent.ACTION_MOVE:
                if (mode == PRESS) decide(e);
                if (mode == SLIDE) onSlide(pressedId, inRowX(e), false);
                else if (mode == SCROLL) {
                    list.scrollTo(list.scroll() + lastY - e.getY());
                    lastY = e.getY();
                    invalidate();
                }
                return true;
            case MotionEvent.ACTION_UP:
                if (mode == PRESS) onTap(pressedId, inRowX(e), downY - top() - list.rowTop(pressed));
                else if (mode == SLIDE) onSlide(pressedId, inRowX(e), true);
                else if (mode == SCROLL) fling();
                end();
                return true;
            case MotionEvent.ACTION_CANCEL:
                end();
                return true;
            default:
                return true;
        }
    }

    private void decide(MotionEvent e) {
        float dx = e.getX() - downX, dy = e.getY() - downY;
        int dir = DeckListLayout.direction(dx, dy, slop);
        if (dir == DeckListLayout.UNDECIDED) return;
        removeCallbacks(longPress);
        invalidate();
        if (dir == DeckListLayout.HORIZONTAL) {
            mode = canSlide(pressedId, downX - list.cellLeft(pressed)) ? SLIDE : NONE;
            if (mode == SLIDE) holdParent(true);   // sürükleme sayfayı kaydırmasın
        } else if (list.canScroll(-dy)) {
            mode = SCROLL;
            lastY = e.getY();
        } else {
            mode = NONE;
            holdParent(false);                     // liste sonunda: sayfa kaysın
        }
    }

    private float inRowX(MotionEvent e) { return e.getX() - list.cellLeft(pressed); }

    private void onHeld() {
        if (mode == PRESS && onLongPress(pressedId, downX - list.cellLeft(pressed), downY - top() - list.rowTop(pressed))) { mode = NONE; invalidate(); }
    }

    private void fling() {
        if (velocity == null) return;
        velocity.computeCurrentVelocity(1000);
        scroller.fling(0, Math.round(list.scroll()), 0, Math.round(-velocity.getYVelocity()), 0, 0, 0, Math.round(list.maxScroll()));
        postInvalidateOnAnimation();
    }

    private void end() {
        removeCallbacks(longPress);
        if (velocity != null) { velocity.recycle(); velocity = null; }
        if (mode == NONE && pressed < 0) return;
        mode = NONE;
        pressed = -1;
        onHold(false);
        invalidate();
    }

    @Override public void computeScroll() {
        if (!scroller.computeScrollOffset()) return;
        list.scrollTo(scroller.getCurrY());
        postInvalidateOnAnimation();
    }

    @Override protected void onDetachedFromWindow() { end(); super.onDetachedFromWindow(); }

    @Override protected final void onDraw(Canvas c) {
        refresh();
        layoutRows();
        float w = getWidth(), h = getHeight(), pad = 14 * d;
        String notice = notice();
        drawCard(c, false, blue);
        drawIcon(c, icon, pad + 8 * d, 20 * d, 17 * d, notice != null ? orange : blue);
        if (notice != null) drawText(c, notice, pad + 24 * d, 24 * d, 12, orange, true, Paint.Align.LEFT, w - 2 * pad - 24 * d);
        else {
            drawText(c, title, pad + 24 * d, 24 * d, 12, subtext, false, Paint.Align.LEFT, w * 0.4f);
            drawText(c, hint(), w - pad, 24 * d, 10, subtext, false, Paint.Align.RIGHT, w * 0.45f);
        }
        if (count() == 0) {
            drawText(c, emptyText(), w / 2, h / 2f + 10 * d, 14, emptyIsError() ? orange : subtext, false, Paint.Align.CENTER, w - 2 * pad);
            return;
        }
        float listHeight = h - top() - 6 * d;
        c.save();
        c.clipRect(0, top(), w, top() + listHeight);
        for (int i = 0; i < count(); i++) {
            if (!list.isVisible(i)) continue;
            float l = list.cellLeft(i), t = top() + list.rowTop(i);
            drawRow(c, i, l, t, l + list.cellWidth(), t + list.rowHeight());
        }
        c.restore();
        float max = list.maxScroll();
        if (max <= 0) return;
        float thumb = Math.max(18 * d, listHeight * listHeight / (listHeight + max)), y = top() + (listHeight - thumb) * list.scroll() / max;
        rect.set(w - 5 * d, y, w - 2 * d, y + thumb);
        fill.setColor(subtext);
        c.drawRoundRect(rect, 1.5f * d, 1.5f * d, fill);
    }
}
