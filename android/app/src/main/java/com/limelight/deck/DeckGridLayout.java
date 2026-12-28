package com.limelight.deck;

import android.content.Context;
import android.view.View;
import android.view.ViewGroup;

/**
 * Deck ızgarası: sütun sayısı ekran sınıfına göre (telefon dikey 4, diğerleri 8), satır yüksekliği hücre genişliğine
 * bağlı. Her çocuk {@link Params} ile sütun/satır/kapsam taşır; yerleşim PC'deki profilden gelir.
 */
public final class DeckGridLayout extends ViewGroup {
    public static final class Params extends ViewGroup.LayoutParams {
        public final int column, row, columnSpan, rowSpan;
        public Params(int column, int row, int columnSpan, int rowSpan) {
            super(MATCH_PARENT, WRAP_CONTENT);
            this.column = column; this.row = row; this.columnSpan = columnSpan; this.rowSpan = rowSpan;
        }
    }

    private final int columns;
    private final int gap;
    private final int minRowHeight;
    private int targetHeight;

    /** Düzenleme: karo sürüklenerek taşınır, köşesindeki çarpıya dokununca silinir. */
    public interface Editor {
        void onMove(View tile, View before);
        void onDelete(View tile);
    }
    private Editor editor;
    private View dragged;
    private float downX, downY;
    private final android.graphics.Paint badge = new android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG);

    public DeckGridLayout(Context c, int columns) {
        super(c);
        this.columns = columns;
        float d = c.getResources().getDisplayMetrics().density;
        this.gap = Math.round(8 * d);
        this.minRowHeight = Math.round(84 * d);
    }

    public void setEditor(Editor e) { editor = e; invalidate(); }

    private float badgeRadius() { return 13 * getResources().getDisplayMetrics().density; }

    @Override public boolean onInterceptTouchEvent(android.view.MotionEvent e) { return editor != null; }

    @android.annotation.SuppressLint("ClickableViewAccessibility")
    @Override public boolean onTouchEvent(android.view.MotionEvent e) {
        if (editor == null) return super.onTouchEvent(e);
        switch (e.getActionMasked()) {
            case android.view.MotionEvent.ACTION_DOWN:
                dragged = at(e.getX(), e.getY(), null);
                downX = e.getX();
                downY = e.getY();
                if (dragged != null) { getParent().requestDisallowInterceptTouchEvent(true); dragged.bringToFront(); }
                return dragged != null;
            case android.view.MotionEvent.ACTION_MOVE:
                if (dragged == null) return true;
                dragged.setTranslationX(e.getX() - downX);
                dragged.setTranslationY(e.getY() - downY);
                dragged.setAlpha(0.8f);
                invalidate();
                return true;
            case android.view.MotionEvent.ACTION_UP: {
                View t = dragged;
                dragged = null;
                if (t == null) return true;
                boolean moved = Math.hypot(e.getX() - downX, e.getY() - downY) > gap * 2;
                boolean onBadge = !moved && downX > t.getRight() - badgeRadius() * 2.2f && downY < t.getTop() + badgeRadius() * 2.2f;
                View target = moved ? at(e.getX(), e.getY(), t) : null;
                settle(t);
                if (onBadge) editor.onDelete(t); else if (target != null) editor.onMove(t, target);
                return true;
            }
            default:
                if (dragged != null) settle(dragged);
                dragged = null;
                return true;
        }
    }

    private void settle(View t) { t.setTranslationX(0); t.setTranslationY(0); t.setAlpha(1); invalidate(); }

    private View at(float x, float y, View except) {
        for (int i = getChildCount() - 1; i >= 0; i--) {
            View v = getChildAt(i);
            if (v != except && x >= v.getLeft() && x < v.getRight() && y >= v.getTop() && y < v.getBottom()) return v;
        }
        return null;
    }

    @Override protected void dispatchDraw(android.graphics.Canvas c) {
        super.dispatchDraw(c);
        if (editor == null) return;
        float r = badgeRadius(), k = r * 0.38f;
        for (int i = 0; i < getChildCount(); i++) {
            View v = getChildAt(i);
            float x = v.getRight() - r + v.getTranslationX(), y = v.getTop() + r + v.getTranslationY();
            badge.setStyle(android.graphics.Paint.Style.FILL);
            badge.setColor(0xFFE5484D);
            c.drawCircle(x, y, r, badge);
            badge.setColor(0xFFFFFFFF);
            badge.setStrokeWidth(r * 0.16f);
            c.drawLine(x - k, y - k, x + k, y + k, badge);
            c.drawLine(x - k, y + k, x + k, y - k, badge);
        }
    }

    private int cell(int width) { return (width - gap * (columns - 1)) / columns; }
    /** Az satırlı sayfada karolar ekranı doldurmak için büyür (telefonda genişliğin en çok 1,6, geniş ekranda 1,3 katı); parmakla basması kolaylaşır. */
    private int rowHeight(int width) {
        int base = Math.max(minRowHeight, Math.round(cell(width) * (columns == 4 ? 0.9f : 0.75f))), rows = 0;
        for (int i = 0; i < getChildCount(); i++) {
            Params p = (Params) getChildAt(i).getLayoutParams();
            rows = Math.max(rows, p.row + p.rowSpan);
        }
        if (rows == 0 || targetHeight <= 0) return base;
        return Math.max(base, Math.min(Math.max(base, Math.round(cell(width) * (columns == 4 ? 1.6f : 1.3f))), (targetHeight - gap * (rows - 1)) / rows));
    }

    /** Sayfanın kaplaması istenen yükseklik (px); 0 ise doğal satır yüksekliği. */
    public void setTargetHeight(int px) { if (targetHeight == px) return; targetHeight = px; requestLayout(); }

    @Override protected void onMeasure(int wSpec, int hSpec) {
        int width = MeasureSpec.getSize(wSpec);
        int cw = cell(width), rh = rowHeight(width), rows = 0;
        for (int i = 0; i < getChildCount(); i++) {
            View v = getChildAt(i);
            Params p = (Params) v.getLayoutParams();
            rows = Math.max(rows, p.row + p.rowSpan);
            v.measure(MeasureSpec.makeMeasureSpec(cw * p.columnSpan + gap * (p.columnSpan - 1), MeasureSpec.EXACTLY),
                      MeasureSpec.makeMeasureSpec(rh * p.rowSpan + gap * (p.rowSpan - 1), MeasureSpec.EXACTLY));
        }
        setMeasuredDimension(width, rows == 0 ? 0 : rows * rh + (rows - 1) * gap);
    }

    @Override protected void onLayout(boolean changed, int l, int t, int r, int b) {
        int width = r - l, cw = cell(width), rh = rowHeight(width);
        int left = (width - cw * columns - gap * (columns - 1)) / 2;   // bölmeden artan pikseller iki yana eşit
        for (int i = 0; i < getChildCount(); i++) {
            View v = getChildAt(i);
            Params p = (Params) v.getLayoutParams();
            int x = left + p.column * (cw + gap), y = p.row * (rh + gap);
            v.layout(x, y, x + v.getMeasuredWidth(), y + v.getMeasuredHeight());
        }
    }
}
