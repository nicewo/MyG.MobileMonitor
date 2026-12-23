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

    public DeckGridLayout(Context c, int columns) {
        super(c);
        this.columns = columns;
        float d = c.getResources().getDisplayMetrics().density;
        this.gap = Math.round(8 * d);
        this.minRowHeight = Math.round(84 * d);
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
        for (int i = 0; i < getChildCount(); i++) {
            View v = getChildAt(i);
            Params p = (Params) v.getLayoutParams();
            int x = p.column * (cw + gap), y = p.row * (rh + gap);
            v.layout(x, y, x + v.getMeasuredWidth(), y + v.getMeasuredHeight());
        }
    }
}
