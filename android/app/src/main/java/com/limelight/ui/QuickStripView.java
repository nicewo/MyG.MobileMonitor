package com.limelight.ui;

import android.content.Context;
import android.content.res.ColorStateList;
import android.graphics.Color;
import android.graphics.Typeface;
import android.graphics.drawable.Drawable;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.text.TextUtils;
import android.view.Gravity;
import android.view.InputDevice;
import android.view.MotionEvent;
import android.view.View;
import android.view.ViewGroup;
import android.view.animation.DecelerateInterpolator;
import android.widget.FrameLayout;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ProgressBar;
import android.widget.ScrollView;
import android.widget.SeekBar;
import android.widget.TextView;

import androidx.core.content.ContextCompat;

import com.limelight.R;

import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.List;

/**
 * Kenardan açılan, içeriğin üstünde yüzen kısayol şeridi. Yayına bağlı değildir: öğeleri {@link #setEntries} ile alır, dokunuşları
 * {@link Listener} ile bildirir. Açıkken bütün alanı kaplar; panelin dışına dokunmak ya da 6 sn dokunmamak kapatır. Odak almaz.
 */
public final class QuickStripView extends FrameLayout {
    public static final long IDLE_MS = 6_000;
    private static final int ANIM_MS = 165, WIDTH = 84, MARGIN = 12;
    private static final float MAX_HEIGHT = 0.88f;

    public interface Listener {
        void onItem(String id);
        /** @return false: uzun basmanın bu öğede anlamı yok, dokunuş sayılır */
        boolean onItemLongPress(String id);
        void onSlider(String id, int value);
        /** En alttaki "tümü" düğmesi. */
        void onAll();
    }

    public static final class Button {
        final String id, label;
        final int icon;
        boolean active, busy, danger, dimmed;

        public Button(String id, int icon, String label) {
            this.id = id;
            this.icon = icon;
            this.label = label;
        }

        public Button active(boolean v) { active = v; return this; }
        /** İstek sürüyor: simge yerine ilerleme gösterilir. */
        public Button busy(boolean v) { busy = v; return this; }
        public Button danger() { danger = true; return this; }
        /** Soluk görünür ama dokunuş yine bildirilir (neden kullanılamadığı söylenebilsin). */
        public Button dimmed(boolean v) { dimmed = v; return this; }
    }

    /** Şeritteki bir satır: tek düğme, bitişik düğmeler ya da kaydırıcı. */
    public static final class Entry {
        final List<Button> buttons;
        final String sliderId, sliderLabel;
        final int value;
        final boolean enabled;

        private Entry(List<Button> buttons, String sliderId, String sliderLabel, int value, boolean enabled) {
            this.buttons = buttons;
            this.sliderId = sliderId;
            this.sliderLabel = sliderLabel;
            this.value = value;
            this.enabled = enabled;
        }

        public static Entry button(Button b) { return group(b); }
        public static Entry group(Button... parts) { return new Entry(Arrays.asList(parts), null, null, 0, true); }
        /** @param value 0-100 */
        public static Entry slider(String id, String label, int value, boolean enabled) {
            return new Entry(Collections.emptyList(), id, label, value, enabled);
        }
    }

    /** Yüksekliği alanın %88'i ile sınırlı dikey panel. */
    private static final class Panel extends LinearLayout {
        Panel(Context c) { super(c); }

        @Override
        protected void onMeasure(int w, int h) {
            super.onMeasure(w, MeasureSpec.makeMeasureSpec((int) (MeasureSpec.getSize(h) * MAX_HEIGHT), MeasureSpec.AT_MOST));
        }
    }

    private final Listener listener;
    private final float d;
    private final Panel panel;
    private final ScrollView scroll;
    private final LinearLayout list;
    private final Runnable idle = this::close;
    private boolean open, right, sliding;
    private List<Entry> deferred;   // kaydırıcı sürüklenirken gelen içerik; sürükleme bitince uygulanır

    public QuickStripView(Context c, Listener listener) {
        super(c);
        this.listener = listener;
        d = getResources().getDisplayMetrics().density;
        setFocusable(false);
        setDescendantFocusability(FOCUS_BLOCK_DESCENDANTS);
        setVisibility(GONE);

        panel = new Panel(c);
        panel.setOrientation(LinearLayout.VERTICAL);
        panel.setClickable(true);   // öğe aralarındaki dokunuş şeridi kapatmaz
        GradientDrawable bg = round(0xE61F242B, 24);
        bg.setStroke(Math.max(1, Math.round(d)), 0x33FFFFFF);
        panel.setBackground(bg);
        panel.setClipToOutline(true);

        list = new LinearLayout(c);
        list.setOrientation(LinearLayout.VERTICAL);
        list.setPadding(dp(4), dp(10), dp(4), dp(6));
        scroll = new ScrollView(c);
        scroll.setFocusable(false);
        scroll.setVerticalScrollBarEnabled(false);
        scroll.setVerticalFadingEdgeEnabled(true);
        scroll.setFadingEdgeLength(dp(24));
        scroll.addView(list, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT));
        panel.addView(scroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1));

        ImageView all = new ImageView(c);
        all.setImageResource(R.drawable.ic_strip_all);
        all.setColorFilter(color(R.color.myg_text));
        all.setScaleType(ImageView.ScaleType.CENTER);
        all.setBackground(ripple(round(0x26FFFFFF, 24), 24));
        all.setContentDescription(c.getString(R.string.myg_strip_all));
        all.setOnClickListener(v -> listener.onAll());
        all.setFocusable(false);
        LinearLayout.LayoutParams allParams = new LinearLayout.LayoutParams(dp(64), dp(48));
        allParams.gravity = Gravity.CENTER_HORIZONTAL;
        allParams.topMargin = dp(4);
        allParams.bottomMargin = dp(10);
        panel.addView(all, allParams);

        addView(panel, new LayoutParams(dp(WIDTH), ViewGroup.LayoutParams.WRAP_CONTENT, Gravity.CENTER_VERTICAL | Gravity.LEFT));
    }

    public boolean isOpen() { return open; }

    /** @param fromRight şerit sağ kenardan gelir */
    public void open(boolean fromRight) {
        if (open) return;
        open = true;
        right = fromRight;
        LayoutParams p = (LayoutParams) panel.getLayoutParams();
        p.gravity = Gravity.CENTER_VERTICAL | (right ? Gravity.RIGHT : Gravity.LEFT);
        p.leftMargin = p.rightMargin = dp(MARGIN);
        panel.setLayoutParams(p);
        scroll.scrollTo(0, 0);
        panel.animate().cancel();
        if (getVisibility() != VISIBLE) panel.setTranslationX(offscreen());
        setVisibility(VISIBLE);
        panel.animate().translationX(0).setDuration(ANIM_MS).setInterpolator(new DecelerateInterpolator()).withEndAction(null);
        restartIdle();
    }

    public void close() {
        if (!open) return;
        open = false;
        removeCallbacks(idle);
        panel.animate().cancel();
        panel.animate().translationX(offscreen()).setDuration(ANIM_MS).setInterpolator(new DecelerateInterpolator())
                .withEndAction(() -> { if (!open) setVisibility(GONE); });
    }

    /** Canlandırmadan kapatır (ör. resim içinde resim). */
    public void closeNow() {
        open = false;
        removeCallbacks(idle);
        panel.animate().cancel();
        setVisibility(GONE);
    }

    private float offscreen() { return (right ? 1 : -1) * dp(WIDTH + MARGIN); }

    private void restartIdle() {
        removeCallbacks(idle);
        if (open) postDelayed(idle, IDLE_MS);
    }

    @Override
    public boolean dispatchTouchEvent(MotionEvent e) {
        int a = e.getActionMasked();
        if (a == MotionEvent.ACTION_UP || a == MotionEvent.ACTION_CANCEL) restartIdle();
        else removeCallbacks(idle);   // parmak basılıyken kapanmaz
        super.dispatchTouchEvent(e);
        return true;
    }

    /** Panelin dışı. Dokunuş burada biter, alttaki ekrana geçmez. */
    @Override
    public boolean onTouchEvent(MotionEvent e) {
        if (e.getActionMasked() == MotionEvent.ACTION_DOWN) close();
        return true;
    }

    /** Fare hareketi, tekerleği ve düğme olayları da alttaki ekrana geçmez. */
    @Override
    public boolean dispatchGenericMotionEvent(MotionEvent e) {
        boolean pointer = e.isFromSource(InputDevice.SOURCE_CLASS_POINTER);
        if (pointer) restartIdle();
        return super.dispatchGenericMotionEvent(e) || pointer;
    }

    @Override
    protected void onDetachedFromWindow() {
        removeCallbacks(idle);
        super.onDetachedFromWindow();
    }

    // ---- İçerik ----

    public void setEntries(List<Entry> entries) {
        if (sliding) {
            deferred = new ArrayList<>(entries);
            return;
        }
        list.removeAllViews();
        for (Entry e : entries) {
            if (e.sliderId != null) addSlider(e);
            else if (e.buttons.size() == 1) list.addView(item(e.buttons.get(0), false), row());
            else addGroup(e.buttons);
        }
    }

    private static LinearLayout.LayoutParams row() {
        return new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT);
    }

    private void addGroup(List<Button> parts) {
        LinearLayout g = new LinearLayout(getContext());
        g.setOrientation(LinearLayout.VERTICAL);
        g.setBackground(round(0x1AFFFFFF, 16));
        for (Button b : parts) g.addView(item(b, true), row());
        LinearLayout.LayoutParams p = row();
        p.bottomMargin = dp(8);
        list.addView(g, p);
    }

    private View item(Button b, boolean grouped) {
        Context c = getContext();
        LinearLayout v = new LinearLayout(c);
        v.setOrientation(LinearLayout.VERTICAL);
        v.setGravity(Gravity.CENTER_HORIZONTAL);
        v.setPadding(0, dp(4), 0, dp(4));
        v.setBackground(ripple(null, 14));

        FrameLayout tile = new FrameLayout(c);
        int idleTile = grouped ? Color.TRANSPARENT : color(R.color.myg_surface_elevated);
        tile.setBackground(round(b.active ? color(R.color.myg_blue) : idleTile, 14));
        View face;
        if (b.busy) {
            ProgressBar bar = new ProgressBar(c, null, android.R.attr.progressBarStyleSmall);
            bar.setIndeterminateTintList(ColorStateList.valueOf(Color.WHITE));
            face = bar;
        } else {
            ImageView icon = new ImageView(c);
            icon.setImageResource(b.icon);
            icon.setColorFilter(b.active ? Color.WHITE : color(b.danger ? R.color.myg_red : R.color.myg_text));
            face = icon;
        }
        tile.addView(face, new LayoutParams(dp(24), dp(24), Gravity.CENTER));
        v.addView(tile, new LinearLayout.LayoutParams(dp(48), dp(48)));

        v.addView(label(b.label, b.active), row());
        v.setAlpha(b.dimmed ? 0.4f : 1);
        v.setSelected(b.active);   // ekran okuyucu "seçili" der
        v.setContentDescription(b.label);
        v.setOnClickListener(x -> listener.onItem(b.id));
        v.setOnLongClickListener(x -> listener.onItemLongPress(b.id));
        v.setFocusable(false);
        return v;
    }

    private TextView label(String text, boolean active) {
        TextView t = new TextView(getContext());
        t.setText(text);
        t.setTextSize(11);
        t.setTextColor(color(R.color.myg_text));
        if (active) t.setTypeface(Typeface.DEFAULT_BOLD);
        t.setGravity(Gravity.CENTER_HORIZONTAL);
        t.setMaxLines(2);
        t.setEllipsize(TextUtils.TruncateAt.END);
        t.setPadding(0, dp(2), 0, 0);
        return t;
    }

    private void addSlider(Entry e) {
        SeekBar bar = new SeekBar(getContext());
        bar.setMax(100);
        bar.setProgress(e.value);
        bar.setEnabled(e.enabled);
        bar.setFocusable(false);
        bar.setPadding(dp(12), 0, dp(12), 0);
        bar.setProgressTintList(ColorStateList.valueOf(color(R.color.myg_blue)));
        bar.setThumbTintList(ColorStateList.valueOf(color(R.color.myg_blue)));
        bar.setContentDescription(e.sliderLabel);
        bar.setOnSeekBarChangeListener(new SeekBar.OnSeekBarChangeListener() {
            @Override
            public void onProgressChanged(SeekBar s, int value, boolean fromUser) {
                if (fromUser) listener.onSlider(e.sliderId, value);
            }

            @Override
            public void onStartTrackingTouch(SeekBar s) { sliding = true; }

            @Override
            public void onStopTrackingTouch(SeekBar s) {
                sliding = false;
                List<Entry> next = deferred;
                deferred = null;
                if (next != null) post(() -> setEntries(next));
            }
        });
        LinearLayout box = new LinearLayout(getContext());
        box.setOrientation(LinearLayout.VERTICAL);
        box.setAlpha(e.enabled ? 1 : 0.4f);
        box.addView(label(e.sliderLabel, false), row());
        box.addView(bar, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(48)));
        list.addView(box, row());
    }

    // ---- Çizim yardımcıları ----

    private int dp(int v) { return Math.round(v * d); }
    private int color(int res) { return ContextCompat.getColor(getContext(), res); }

    private GradientDrawable round(int color, int radius) {
        GradientDrawable g = new GradientDrawable();
        g.setColor(color);
        g.setCornerRadius(radius * d);
        return g;
    }

    private Drawable ripple(Drawable content, int radius) {
        return new RippleDrawable(ColorStateList.valueOf(0x33FFFFFF), content, round(Color.WHITE, radius));
    }
}
