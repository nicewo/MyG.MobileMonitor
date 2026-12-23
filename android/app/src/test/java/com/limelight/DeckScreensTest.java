package com.limelight;

import static org.junit.Assert.*;
import static org.robolectric.Shadows.shadowOf;

import android.content.Context;
import android.content.Intent;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.os.Looper;
import android.view.View;
import android.view.ViewGroup;
import android.widget.TextView;

import androidx.test.core.app.ApplicationProvider;

import com.limelight.deck.DeckActivity;
import com.limelight.deck.DeckGridLayout;
import com.limelight.deck.DeckTelemetry;

import org.json.JSONArray;
import org.json.JSONObject;
import org.junit.BeforeClass;
import org.junit.Test;
import org.junit.runner.RunWith;
import org.robolectric.Robolectric;
import org.robolectric.RobolectricTestRunner;
import org.robolectric.annotation.Config;
import org.robolectric.annotation.GraphicsMode;

import java.io.File;
import java.io.FileOutputStream;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.List;

/** Deck paneli: PC'den gelen profil ve ölçümlerle gerçek çizim. MYG_SCREENSHOT_DIR verilirse PNG kaydedilir. */
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = {33}, qualifiers = "w412dp-h892dp-xxhdpi", shadows = {com.limelight.shadows.ShadowMoonBridge.class, com.limelight.shadows.ShadowGameManager.class})
@RunWith(RobolectricTestRunner.class)
public class DeckScreensTest {
    private static final String TABLET = "w1280dp-h800dp-land-hdpi";
    private static int next;

    @BeforeClass
    public static void quiet() { TestLogSuppressor.install(); }

    private static JSONObject page(String id, String title, String... widgets) throws Exception {
        JSONArray ws = new JSONArray();
        for (String w : widgets) {
            JSONObject o = new JSONObject().put("id", "w" + ++next).put("title", JSONObject.NULL).put("span", JSONObject.NULL).put("minutes", JSONObject.NULL);
            if (w.contains(".") || w.contains(":")) o.put("type", "action").put("action", w);
            else o.put("type", w).put("action", JSONObject.NULL);
            ws.put(o);
        }
        return new JSONObject().put("id", id).put("title", title).put("widgets", ws).put("layouts", new JSONObject());
    }

    private static JSONObject profile() throws Exception {
        return new JSONObject().put("id", "default").put("revision", 1).put("content", new JSONObject().put("name", "Varsayılan").put("pages", new JSONArray(Arrays.asList(
                page("main", "Ana", "media", "volume", "clock", "cpu", "ram", "gpu", "mic", "win.desktop", "screen.snip", "win.explorer", "app.browser", "win.taskView", "win.clipboard", "power.lock"),
                page("clip", "Pano", "clipboard", "edit.copy", "edit.paste", "edit.cut", "edit.selectAll", "edit.undo", "edit.redo", "edit.save", "win.clipboard"),
                page("sc", "Kısayollar", "edit.copy", "edit.paste", "edit.cut", "edit.selectAll", "edit.undo", "edit.redo", "edit.save", "edit.find", "win.snapLeft", "win.snapRight", "win.maximize",
                        "win.nextMonitor", "win.switchApp", "win.desktopLeft", "win.desktopRight", "win.closeWindow", "web.back", "web.forward", "web.refresh", "web.newTab", "web.closeTab", "web.reopenTab", "shortcut:s1", "shortcut:yok"),
                page("system", "Sistem", "cpu", "gpu", "ram", "disk", "network", "storage", "process", "uptime", "battery", "win.taskManager", "win.settings"),
                page("tools", "Araçlar", "brightness", "timer", "stopwatch", "app.calculator", "app.notepad", "app.terminal", "screen.shot", "screen.record", "screen.off", "power.sleep", "power.restart", "power.shutdown", "power.cancel")))));
    }

    private static JSONObject metric(String id, String unit, double v, String text) throws Exception {
        JSONArray h = new JSONArray();
        for (int i = 0; i < 60; i++) h.put(v * (0.6 + 0.4 * Math.abs(Math.sin(i / 6.0))));
        return new JSONObject().put("id", id).put("unit", unit).put("status", "ok").put("value", v).put("text", text == null ? JSONObject.NULL : text).put("history", h);
    }

    private static DeckActivity deck() throws Exception {
        Context c = ApplicationProvider.getApplicationContext();
        DeckActivity a = Robolectric.buildActivity(DeckActivity.class, new Intent(c, DeckActivity.class)
                .putExtra(DeckActivity.EXTRA_UUID, "u").putExtra(DeckActivity.EXTRA_NAME, "ATOLYE-PC-01")).setup().get();
        a.onStatus("Bağlı", true);
        a.onReady(new JSONObject().put("canControlPc", true));
        a.onProfile(profile());
        a.onShortcuts(new JSONObject().put("shortcuts", new JSONArray().put(new JSONObject().put("id", "s1").put("title", "Projeler").put("kind", "folder").put("icon", JSONObject.NULL))));
        a.onTelemetrySnapshot(new JSONObject().put("intervalMs", 1000).put("metrics", new JSONArray(Arrays.asList(
                metric("cpu.usage", "%", 37, null), metric("gpu.usage", "%", 62, null), metric("gpu.memoryUsed", "B", 3.2e9, null), metric("ram.usage", "%", 58, null), metric("ram.used", "B", 9.3e9, null), metric("ram.total", "B", 16e9, null),
                metric("disk.activity", "%", 8, null), metric("disk.read", "B/s", 2.4e6, null), metric("disk.write", "B/s", 8e5, null), metric("net.down", "B/s", 5.1e6, null), metric("net.up", "B/s", 3e5, null),
                metric("audio.volume", "%", 45, null), metric("audio.muted", "", 0, null), metric("mic.muted", "", 1, null), metric("display.brightness", "%", 70, null),
                metric("battery.level", "%", 82, null), metric("battery.charging", "", 1, null), metric("system.uptime", "s", 200_000, null), metric("storage.used", "%", 71, null), metric("storage.free", "B", 1.38e11, null),
                metric("process.top", "%", 14, "devenv"), metric("media.playing", "", 1, null), metric("media.title", "", 0, "Gece Vardiyası"), metric("media.artist", "", 0, "Atölye Radyo"), metric("media.position", "s", 83, null), metric("media.duration", "s", 214, null)))));
        shadowOf(Looper.getMainLooper()).idleFor(java.time.Duration.ofMillis(300));
        return a;
    }

    private static <T extends View> List<T> all(View v, Class<T> type) {
        List<T> l = new ArrayList<>();
        if (type.isInstance(v)) l.add(type.cast(v));
        if (v instanceof ViewGroup) for (int i = 0; i < ((ViewGroup) v).getChildCount(); i++) l.addAll(all(((ViewGroup) v).getChildAt(i), type));
        return l;
    }

    private static void tab(DeckActivity a, String title) {
        for (TextView t : all(a.getWindow().getDecorView(), TextView.class)) if (title.contentEquals(t.getText())) { t.performClick(); break; }
        shadowOf(Looper.getMainLooper()).idleFor(java.time.Duration.ofMillis(300));
    }

    private static void shot(DeckActivity a, String name) throws Exception {
        View v = a.getWindow().getDecorView();
        Bitmap b = Bitmap.createBitmap(v.getWidth(), v.getHeight(), Bitmap.Config.ARGB_8888);
        v.draw(new Canvas(b));
        String dir = System.getenv("MYG_SCREENSHOT_DIR");
        if (dir == null || dir.isEmpty()) return;
        try (FileOutputStream o = new FileOutputStream(new File(dir, name + ".png"))) { b.compress(Bitmap.CompressFormat.PNG, 100, o); }
    }

    private void pages(String prefix) throws Exception {
        DeckActivity a = deck();
        assertEquals(14, all(a.getWindow().getDecorView(), DeckGridLayout.class).get(0).getChildCount());
        shot(a, prefix + "ana");
        tab(a, "Pano");
        a.onClipboard(new JSONObject().put("items", new JSONArray(Arrays.asList(clip(4, "192.168.1.36"), clip(3, "git merge --ff-only origin/feature/deck"),
                clip(2, "Merhaba,\nteklif ekte. Pano ölçülerini yarın netleştirip dönüş yapacağım, iyi çalışmalar."), clip(1, "D2000")))));
        shot(a, prefix + "pano");
        tab(a, "Kısayollar");
        assertEquals(24, all(a.getWindow().getDecorView(), DeckGridLayout.class).get(0).getChildCount());
        shot(a, prefix + "kisayollar");
        tab(a, "Sistem");
        shot(a, prefix + "sistem");
        tab(a, "Araçlar");
        View timer = all(a.getWindow().getDecorView(), DeckGridLayout.class).get(0).getChildAt(1);
        timer.performClick();
        shadowOf(Looper.getMainLooper()).idleFor(java.time.Duration.ofSeconds(65));
        shot(a, prefix + "araclar");
        timer.performLongClick();
    }

    private static JSONObject clip(int id, String text) throws Exception { return new JSONObject().put("id", id).put("text", text).put("truncated", false); }

    @Test public void swipeTurnsPagesAndStopsAtEnds() throws Exception {
        DeckActivity a = deck();
        java.lang.reflect.Method turn = DeckActivity.class.getDeclaredMethod("turnPage", int.class);
        turn.setAccessible(true);
        assertEquals(false, turn.invoke(a, -1));
        for (int i = 0; i < 4; i++) assertEquals(true, turn.invoke(a, 1));
        assertEquals(false, turn.invoke(a, 1));
    }

    @Test public void idleScreenDimsAndFirstTouchOnlyWakes() throws Exception {
        DeckActivity a = deck();
        shadowOf(Looper.getMainLooper()).idleFor(java.time.Duration.ofMinutes(6));
        assertEquals(0.01f, a.getWindow().getAttributes().screenBrightness, 0.001f);
        long t = android.os.SystemClock.uptimeMillis();
        assertTrue(a.dispatchTouchEvent(android.view.MotionEvent.obtain(t, t, android.view.MotionEvent.ACTION_DOWN, 100, 500, 0)));
        assertEquals(android.view.WindowManager.LayoutParams.BRIGHTNESS_OVERRIDE_NONE, a.getWindow().getAttributes().screenBrightness, 0.001f);
        assertTrue(a.dispatchTouchEvent(android.view.MotionEvent.obtain(t, t + 50, android.view.MotionEvent.ACTION_UP, 100, 500, 0)));
    }

    @Test public void lastPcIsOpenedOnlyOnceWhenOnline() {
        com.limelight.nvstream.http.ComputerDetails d = new com.limelight.nvstream.http.ComputerDetails();
        d.uuid = "u"; d.state = com.limelight.nvstream.http.ComputerDetails.State.ONLINE;
        d.pairState = com.limelight.nvstream.http.PairingManager.PairState.PAIRED;
        assertTrue(PcView.shouldAutoConnect(true, false, true, "U", d));
        assertFalse(PcView.shouldAutoConnect(false, false, true, "u", d));
        assertFalse(PcView.shouldAutoConnect(true, true, true, "u", d));
        assertFalse(PcView.shouldAutoConnect(true, false, false, "u", d));
        assertFalse(PcView.shouldAutoConnect(true, false, true, "x", d));
        d.state = com.limelight.nvstream.http.ComputerDetails.State.OFFLINE;
        assertFalse(PcView.shouldAutoConnect(true, false, true, "u", d));
    }

    @Test public void phonePages() throws Exception { pages("deck-telefon-"); }

    @Test @Config(qualifiers = TABLET) public void tabletPages() throws Exception { pages("deck-tablet-"); }

    /** Yatay telefonda panel kaydırmadan sığar, dikeyde alt boşluk kalmaz. */
    @Test @Config(qualifiers = "w900dp-h411dp-land-420dpi") public void landscapePhoneFits() throws Exception {
        DeckActivity a = deck();
        shot(a, "deck-yatay-ana");
        assertFits(a, 0.95f);
    }

    @Test @Config(qualifiers = "w411dp-h900dp-port-420dpi") public void portraitPhoneFills() throws Exception {
        DeckActivity a = deck();
        shot(a, "deck-dikey-ana");
        assertFits(a, 0.95f);
    }

    private static void assertFits(DeckActivity a, float minFill) {
        android.widget.ScrollView s = all(a.getWindow().getDecorView(), android.widget.ScrollView.class).get(0);
        int h = a.getWindow().getDecorView().getHeight();
        assertEquals(h, s.getHeight());                       // sistem çubuklarına yer ayrılmaz
        assertTrue(s.getChildAt(0).getHeight() <= h);         // kaydırma gerekmez
        int[] at = new int[2];
        View grid = all(s, DeckGridLayout.class).get(0);
        grid.getLocationInWindow(at);
        assertTrue("doluluk " + (at[1] + grid.getHeight()) + "/" + h, at[1] + grid.getHeight() >= h * minFill);
    }

    @Test public void pressingWithoutPermissionExplainsWhy() throws Exception {
        DeckActivity a = deck();
        a.onReady(new JSONObject().put("canControlPc", false));
        all(a.getWindow().getDecorView(), DeckGridLayout.class).get(0).getChildAt(7).performClick();
        boolean told = false;
        for (TextView t : all(a.getWindow().getDecorView(), TextView.class)) told |= t.getText().toString().contains("kontrol edebilir");
        assertTrue(told);
    }

    private static JSONObject empty(String id, String status) throws Exception {
        return new JSONObject().put("id", id).put("status", status).put("value", JSONObject.NULL).put("text", JSONObject.NULL);
    }

    /** PC'de medya çalmıyor, pil yok, sayaçlar ilk örnekte: değersiz ölçümler hem anlık hem geçmişte gelir. */
    @Test public void metricsWithoutValueDoNotCrash() throws Exception {
        DeckActivity a = deck();
        a.onTelemetryDelta(new JSONObject().put("values", new JSONArray(Arrays.asList(
                empty("media.playing", "unavailable"), empty("media.title", "unavailable"), empty("audio.volume", "unavailable"), empty("mic.muted", "unavailable"), empty("cpu.usage", "pending")))));
        a.onTelemetrySnapshot(new JSONObject().put("metrics", new JSONArray(Arrays.asList(
                empty("ram.usage", "pending").put("unit", "%").put("history", new JSONArray().put(JSONObject.NULL).put(12.5).put(JSONObject.NULL)),
                empty("audio.volume", "pending").put("unit", "%").put("history", new JSONArray())))));
        shot(a, "deck-degersiz");
    }

    @Test public void onlyVisiblePageMetricsAreRequested() throws Exception {
        JSONArray pages = profile().getJSONObject("content").getJSONArray("pages");
        assertTrue(DeckTelemetry.metricsForPage(pages.getJSONObject(0)).contains("media.title"));
        assertTrue(DeckTelemetry.metricsForPage(pages.getJSONObject(1)).isEmpty());
        for (int i = 0; i < pages.length(); i++) assertTrue(DeckTelemetry.metricsForPage(pages.getJSONObject(i)).size() <= 32);
    }
}
