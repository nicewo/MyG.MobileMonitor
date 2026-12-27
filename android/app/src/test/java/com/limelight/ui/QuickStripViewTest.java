package com.limelight.ui;

import static org.junit.Assert.*;
import static org.robolectric.Shadows.shadowOf;

import android.app.Activity;
import android.content.Context;
import android.os.Looper;
import android.os.SystemClock;
import android.view.MotionEvent;
import android.view.View;
import android.view.ViewConfiguration;
import android.widget.FrameLayout;

import com.limelight.R;

import org.junit.Before;
import org.junit.Test;
import org.junit.runner.RunWith;
import org.robolectric.Robolectric;
import org.robolectric.RobolectricTestRunner;
import org.robolectric.annotation.Config;

import java.time.Duration;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.List;

/** Tutamak ile şeridin dokunuşları: hangisi açar, kapatır ve hangisi alttaki ekrana geçmez. */
@Config(sdk = {33}, qualifiers = "w1000dp-h600dp-land-mdpi")
@RunWith(RobolectricTestRunner.class)
public class QuickStripViewTest {
    private final List<String> log = new ArrayList<>();
    private FrameLayout host;
    private QuickStripView strip;
    private EdgeHandleView handle;
    private int below;   // alttaki ekrana ulaşan dokunuş

    @Before public void setUp() {
        Activity a = Robolectric.buildActivity(Activity.class).setup().get();
        host = new FrameLayout(a);
        View stream = new View(a);
        stream.setOnTouchListener((v, e) -> { below++; return true; });
        host.addView(stream, new FrameLayout.LayoutParams(-1, -1));
        handle = new EdgeHandleView(host, a.getSharedPreferences("t", Context.MODE_PRIVATE), () -> log.add("aç"));
        strip = new QuickStripView(a, new QuickStripView.Listener() {
            @Override public void onItem(String id) { log.add(id); }
            @Override public boolean onItemLongPress(String id) { return false; }
            @Override public void onSlider(String id, int value) { }
            @Override public void onAll() { log.add("tümü"); }
        });
        strip.setEntries(Arrays.asList(
                QuickStripView.Entry.group(new QuickStripView.Button("a", R.drawable.ic_strip_extend, "A").active(true),
                        new QuickStripView.Button("b", R.drawable.ic_strip_mirror, "B").busy(true)),
                QuickStripView.Entry.slider("s", "S", 40, true),
                QuickStripView.Entry.button(new QuickStripView.Button("c", R.drawable.ic_strip_win, "C"))));
        host.addView(strip, new FrameLayout.LayoutParams(-1, -1));
        a.setContentView(host);
        layout();
    }

    private void layout() {
        shadowOf(Looper.getMainLooper()).idle();
        host.measure(View.MeasureSpec.makeMeasureSpec(1000, View.MeasureSpec.EXACTLY), View.MeasureSpec.makeMeasureSpec(600, View.MeasureSpec.EXACTLY));
        host.layout(0, 0, 1000, 600);
    }

    private void touch(int action, float x, float y) {
        MotionEvent e = MotionEvent.obtain(SystemClock.uptimeMillis(), SystemClock.uptimeMillis(), action, x, y, 0);
        host.dispatchTouchEvent(e);
        e.recycle();
    }

    private void tap(float x, float y) {
        touch(MotionEvent.ACTION_DOWN, x, y);
        touch(MotionEvent.ACTION_UP, x, y);
    }

    private float handleY() { return handle.getY() + handle.getHeight() / 2f; }

    @Test public void tapOnHandleOpensAndStaysOffStream() {
        tap(5, handleY());
        assertEquals(Arrays.asList("aç"), log);
        assertEquals(0, below);
        tap(5, 500);   // aynı kenar, tutamağın dışı
        assertEquals(2, below);
    }

    @Test public void inwardSwipeOpensOnce() {
        touch(MotionEvent.ACTION_DOWN, 5, handleY());
        touch(MotionEvent.ACTION_MOVE, 60, handleY());
        touch(MotionEvent.ACTION_MOVE, 120, handleY());
        touch(MotionEvent.ACTION_UP, 120, handleY());
        assertEquals(Arrays.asList("aç"), log);
    }

    @Test public void heldHandleMovesToOtherEdge() {
        touch(MotionEvent.ACTION_DOWN, 5, handleY());
        shadowOf(Looper.getMainLooper()).idleFor(Duration.ofMillis(ViewConfiguration.getLongPressTimeout() + 50));
        touch(MotionEvent.ACTION_MOVE, 900, 400);
        touch(MotionEvent.ACTION_UP, 900, 400);
        assertTrue(handle.isOnRight());
        assertEquals(1000 - handle.getWidth(), handle.getX(), 0.5f);
        assertTrue(log.isEmpty());
        assertEquals(0, below);
    }

    @Test public void outsideTouchClosesWithoutReachingStream() {
        strip.open(false);
        layout();
        tap(700, 300);
        assertFalse(strip.isOpen());
        assertEquals(0, below);
    }

    @Test public void closesWhenIdle() {
        strip.open(false);
        shadowOf(Looper.getMainLooper()).idleFor(Duration.ofMillis(QuickStripView.IDLE_MS - 500));
        assertTrue(strip.isOpen());
        shadowOf(Looper.getMainLooper()).idleFor(Duration.ofSeconds(2));
        assertFalse(strip.isOpen());
        assertEquals(View.GONE, strip.getVisibility());
    }

    @Test public void panelIsLimitedAndNeverTakesFocus() {
        List<QuickStripView.Entry> many = new ArrayList<>();
        for (int i = 0; i < 30; i++) many.add(QuickStripView.Entry.button(new QuickStripView.Button("i" + i, R.drawable.ic_strip_win, "Öğe")));
        strip.setEntries(many);
        strip.open(true);
        layout();
        View panel = strip.getChildAt(0);
        assertEquals(84, panel.getWidth());
        assertTrue(panel.getHeight() <= 600 * 0.88f);
        assertEquals(1000 - 12, panel.getRight());
        assertFalse(strip.hasFocusable());
    }
}
