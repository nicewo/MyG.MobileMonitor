package com.limelight.preferences;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.Path;
import android.graphics.Rect;
import android.graphics.RectF;
import android.view.View;

import androidx.annotation.NonNull;
import androidx.core.content.ContextCompat;
import androidx.preference.PreferenceCategory;
import androidx.preference.PreferenceGroupAdapter;
import androidx.recyclerview.widget.RecyclerView;

import com.limelight.R;

/** Ayar satırlarını, başlıklar arasında kalan her grup tek MYG kartı olacak şekilde çizer. */
final class CardGroupDecoration extends RecyclerView.ItemDecoration {
    private final Paint fill = new Paint(Paint.ANTI_ALIAS_FLAG), line = new Paint(Paint.ANTI_ALIAS_FLAG);
    private final Path path = new Path();
    private final RectF r = new RectF();
    private final float radius, hair, inset;

    CardGroupDecoration(Context c) {
        float d = c.getResources().getDisplayMetrics().density;
        radius = 12 * d; hair = d; inset = 16 * d;
        fill.setColor(ContextCompat.getColor(c, R.color.myg_card));
        line.setColor(ContextCompat.getColor(c, R.color.myg_card_border));
        line.setStyle(Paint.Style.STROKE);
        line.setStrokeWidth(d);
    }

    /** Satır mı (kart içinde), başlık ya da liste dışı mı? */
    private static boolean row(RecyclerView rv, int pos) {
        if (!(rv.getAdapter() instanceof PreferenceGroupAdapter)) return false;
        PreferenceGroupAdapter a = (PreferenceGroupAdapter) rv.getAdapter();
        return pos >= 0 && pos < a.getItemCount() && !(a.getItem(pos) instanceof PreferenceCategory);
    }

    @Override
    public void getItemOffsets(@NonNull Rect out, @NonNull View v, @NonNull RecyclerView rv, @NonNull RecyclerView.State s) {
        int pos = rv.getChildAdapterPosition(v);
        if (row(rv, pos) && pos == rv.getAdapter().getItemCount() - 1) out.bottom = Math.round(inset);
    }

    @Override
    public void onDraw(@NonNull Canvas c, @NonNull RecyclerView rv, @NonNull RecyclerView.State s) {
        for (int i = 0; i < rv.getChildCount(); i++) {
            View v = rv.getChildAt(i);
            int pos = rv.getChildAdapterPosition(v);
            if (!row(rv, pos)) continue;
            boolean first = !row(rv, pos - 1), last = !row(rv, pos + 1);
            float t = v.getTop() + v.getTranslationY(), b = v.getBottom() + v.getTranslationY(), h = hair / 2;
            r.set(v.getLeft() + h, first ? t + h : t, v.getRight() - h, last ? b - h : b);
            float tr = first ? radius : 0, br = last ? radius : 0;
            path.reset();
            path.addRoundRect(r, new float[] { tr, tr, tr, tr, br, br, br, br }, Path.Direction.CW);
            c.drawPath(path, fill);
            // Çerçeve: yanlar her satırda, üst/alt kenar yalnızca kartın ucunda
            path.reset();
            path.moveTo(r.left, last ? r.bottom - radius : r.bottom);
            path.lineTo(r.left, first ? r.top + radius : r.top);
            if (first) {
                path.arcTo(new RectF(r.left, r.top, r.left + 2 * radius, r.top + 2 * radius), 180, 90);
                path.arcTo(new RectF(r.right - 2 * radius, r.top, r.right, r.top + 2 * radius), 270, 90);
            } else {
                path.moveTo(r.right, r.top);
            }
            path.lineTo(r.right, last ? r.bottom - radius : r.bottom);
            if (last) {
                path.arcTo(new RectF(r.right - 2 * radius, r.bottom - 2 * radius, r.right, r.bottom), 0, 90);
                path.arcTo(new RectF(r.left, r.bottom - 2 * radius, r.left + 2 * radius, r.bottom), 90, 90);
            }
            c.drawPath(path, line);
            if (!last) c.drawLine(r.left + inset, b, r.right - inset, b, line);
        }
    }
}
