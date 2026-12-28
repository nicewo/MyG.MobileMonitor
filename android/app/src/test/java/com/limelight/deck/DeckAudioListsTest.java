package com.limelight.deck;

import static org.junit.Assert.*;
import static org.robolectric.Shadows.shadowOf;

import android.app.Activity;
import android.os.Looper;
import android.os.SystemClock;
import android.view.MotionEvent;
import android.widget.FrameLayout;

import org.json.JSONArray;
import org.json.JSONObject;
import org.junit.Test;
import org.junit.runner.RunWith;
import org.robolectric.Robolectric;
import org.robolectric.RobolectricTestRunner;
import org.robolectric.annotation.Config;

import java.time.Duration;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.List;

/** Uygulama sesleri ve ses çıkışı karoları: liste durumu, kaydırma ölçüleri ve parmak hareketleri. */
@Config(sdk = {33}, qualifiers = "w800dp-h600dp-mdpi")
@RunWith(RobolectricTestRunner.class)
public class DeckAudioListsTest {
    private static String app(String id, int volume) { return "{\"id\":\"" + id + "\",\"name\":\"" + id + "\",\"volume\":" + volume + ",\"muted\":false}"; }
    private static String apps(String... ids) {
        List<String> l = new ArrayList<>();
        for (String id : ids) l.add(app(id, 80));
        return l.toString();
    }
    private static String out(String id, boolean selected, boolean hidden) {
        return "{\"id\":\"" + id + "\",\"name\":\"" + id + "\",\"kind\":\"speaker\",\"selected\":" + selected + ",\"hidden\":" + hidden + "}";
    }
    private static String outs(String selected, String... ids) {
        List<String> l = new ArrayList<>();
        for (String id : ids) l.add(out(id, id.equals(selected), false));
        return l.toString();
    }
    private static List<String> ids(DeckMixerList m) {
        List<String> l = new ArrayList<>();
        for (DeckMixerList.App a : m.apps()) l.add(a.id);
        return l;
    }

    // ---- Uygulama listesi ----

    @Test public void orderIsFrozenWhileTouching() {
        DeckMixerList m = new DeckMixerList();
        m.update(apps("a", "b", "c"));
        m.setHeld(true);
        m.update("[" + app("c", 10) + "," + app("yeni", 5) + "," + app("a", 20) + "]");
        assertEquals(Arrays.asList("a", "b", "c", "yeni"), ids(m));
        assertEquals(20, m.apps().get(0).volume);      // değerler güncellenir
        m.setHeld(false);
        assertEquals(Arrays.asList("c", "yeni", "a"), ids(m));
    }

    @Test public void oldPcAndBrokenTextAreTolerated() {
        DeckMixerList m = new DeckMixerList();
        m.update(apps("a"));
        assertFalse(m.apps().get(0).active);
        assertNull(m.solo());
        m.update("[{\"id\":\"a\"}]");
        assertTrue(m.apps().isEmpty());
        m.update("bozuk");
        assertTrue(m.apps().isEmpty());
    }

    @Test public void soloIsReported() {
        DeckMixerList m = new DeckMixerList();
        m.update("[" + app("a", 1) + "," + app("b", 1).replace("}", ",\"solo\":true,\"active\":true,\"level\":40}") + "]");
        assertEquals("b", m.solo().id);
        assertEquals(40, m.apps().get(1).level);
    }

    @Test public void initials() {
        assertEquals("G", DeckMixerView.initial(" google"));
        assertEquals("?", DeckMixerView.initial(" "));
    }

    // ---- Çıkış listesi ----

    @Test public void lostOutputIsAnnounced() {
        DeckOutputList o = new DeckOutputList();
        o.update(outs("tv", "hp", "tv"), 0);
        assertNull(o.notice(0));
        o.update(outs("hp", "hp"), 1_000);
        assertEquals("tv artık bağlı değil · ses şimdi: hp", o.notice(1_000));
        assertNull(o.notice(1_000 + DeckOutputList.NOTICE_MS));
    }

    @Test public void ordinaryChangesAreSilent() {
        DeckOutputList o = new DeckOutputList();
        o.update(outs("tv", "hp", "tv", "usb"), 0);
        o.update(outs("hp", "hp", "tv", "usb"), 1);      // Windows'tan değişti
        o.update(outs("hp", "hp", "tv"), 2);             // kullanılmayan cihaz çıktı
        o.update("", 3);                                 // bağlantı koptu
        assertTrue(o.items().isEmpty());
        o.update(outs("tv", "tv"), 4);
        assertNull(o.notice(4));
        o.update("[" + out("sanal", true, true) + "," + out("hp", false, false) + "]", 5);
        long now = 5 + DeckOutputList.NOTICE_MS;         // "tv" uyarısı bitsin
        o.update(outs("hp", "hp"), now);                 // gizli cihaz seçili değilken listelenmez
        assertNull(o.notice(now));
    }

    @Test public void selectionIsPendingUntilConfirmedLostOrExpired() {
        DeckOutputList o = new DeckOutputList();
        o.update(outs("hp", "hp", "tv"), 0);
        o.select("tv", 0);
        assertEquals("tv", o.pending(1).id);
        assertNull(o.pending(DeckOutputList.PENDING_MS));
        o.update(outs("tv", "hp", "tv"), 2);
        assertNull(o.pending(3));
        o.select("hp", 10);
        o.update(outs("tv", "tv"), 11);
        assertNull(o.pending(12));
        assertEquals("hp artık bağlı değil · ses şimdi: tv", o.notice(12));
    }

    private static String tablet(String name, String device) {
        return "{\"name\":\"" + name + "\",\"selected\":" + (device != null) + (device == null ? "" : ",\"device\":\"" + device + "\",\"deviceName\":\"Salon\"") + "}";
    }

    @Test public void tabletRowFollowsPc() {
        DeckOutputList o = new DeckOutputList();
        o.update(outs("hp", "hp"), "", "ben", 0);         // eski PC: satır yok
        assertEquals(1, o.items().size());
        o.update(outs("hp", "hp"), tablet("Tablet", null), "ben", 1);
        assertEquals("Tablet", o.items().get(1).name);
        assertFalse(o.items().get(1).selected);
        o.select(DeckOutputList.TABLET, 2);
        o.update(outs(null, "hp"), tablet("Tablet + PC", "ben"), "ben", 3);
        assertNull(o.pending(4));
        assertEquals("Tablet + PC", o.items().get(1).name);
        assertTrue(o.items().get(1).selected);
        o.update(outs(null, "hp"), tablet("Tablet", "diger"), "ben", 5);
        assertEquals("Tablet · Salon", o.items().get(1).name);
        assertFalse(o.items().get(1).selected);
        o.update(outs(null, "hp"), tablet("Tablet", "ben"), "ben", 6);
        o.update(outs("hp", "hp"), "", "ben", 7);         // yayın başladı: cihaz kaybolmuş sayılmaz
        assertEquals(1, o.items().size());
        assertNull(o.notice(8));
        o.update("", tablet("Tablet", null), "ben", 9);
        assertTrue(o.items().isEmpty());
    }

    // ---- Ölçüler ve yön ----

    @Test public void rowsScrollWithinLimits() {
        DeckListLayout l = new DeckListLayout();
        l.set(400, 170, 50, 1, 3);
        assertEquals(0, l.maxScroll(), 0);
        assertEquals(2, l.indexAt(10, 169));
        l.set(400, 170, 50, 1, 5);
        assertFalse(l.canScroll(-1));
        l.scrollTo(1_000);
        assertEquals(5 * 170 / 3f - 170, l.scroll(), 0.01f);
        assertFalse(l.canScroll(1));
        assertEquals(4, l.indexAt(10, 169));
        assertFalse(l.isVisible(0));
        l.set(400, 170, 50, 1, 2);                       // liste kısaldı
        assertEquals(0, l.scroll(), 0);
        assertEquals(-1, l.indexAt(10, 169));
        l.set(400, 170, 50, 2, 3);
        assertEquals(1, l.indexAt(300, 5));
        assertEquals(-1, l.indexAt(300, 60));
        assertEquals(-1, l.indexAt(10, -1));
    }

    @Test public void firstDirectionDecides() {
        assertEquals(DeckListLayout.UNDECIDED, DeckListLayout.direction(8, -8, 8));
        assertEquals(DeckListLayout.HORIZONTAL, DeckListLayout.direction(-20, 10, 8));
        assertEquals(DeckListLayout.VERTICAL, DeckListLayout.direction(10, 20, 8));
    }

    // ---- Parmak ----

    private final List<String> sent = new ArrayList<>();
    private final DeckTile.Host host = new DeckTile.Host() {
        @Override public void command(String widgetId, String command, Double value) { sent.add(value == null ? command : command + "=" + Math.round(value)); }
        @Override public void confirmCommand(String widgetId, String command, String title) { fail(); }
    };

    /** 3 satır görünür, satır yüksekliği 54; kaydırıcı x 58-338, sustur düğmesi x > 348. */
    private DeckMixerView mixer(String... ids) throws Exception {
        DeckTelemetry t = new DeckTelemetry();
        t.applySnapshot(new JSONObject().put("metrics", new JSONArray().put(new JSONObject().put("id", "audio.apps").put("status", "ok").put("value", ids.length).put("text", apps(ids)))));
        Activity a = Robolectric.buildActivity(Activity.class).setup().get();
        DeckMixerView v = new DeckMixerView(a, "w", "", t, host);
        a.setContentView(v, new FrameLayout.LayoutParams(400, 202));
        shadowOf(Looper.getMainLooper()).idleFor(Duration.ofMillis(100));
        assertEquals(400, v.getWidth());
        v.refresh();
        return v;
    }

    private static void touch(DeckTile v, int action, float x, float y) {
        long now = SystemClock.uptimeMillis();
        MotionEvent e = MotionEvent.obtain(now, now, action, x, y, 0);
        v.onTouchEvent(e);
        e.recycle();
    }

    @Test public void tapMutesOrSetsLevel() throws Exception {
        DeckMixerView v = mixer("a", "b");
        touch(v, MotionEvent.ACTION_DOWN, 370, 34 + 27);
        touch(v, MotionEvent.ACTION_UP, 370, 34 + 27);
        touch(v, MotionEvent.ACTION_DOWN, 198, 34 + 54 + 40);
        touch(v, MotionEvent.ACTION_UP, 198, 34 + 54 + 40);
        touch(v, MotionEvent.ACTION_DOWN, 198, 34 + 10);   // ada dokunmak sesi değiştirmez
        touch(v, MotionEvent.ACTION_UP, 198, 34 + 10);
        assertEquals(Arrays.asList("mute:a", "set:b=50"), sent);
    }

    @Test public void verticalDragScrollsAndHorizontalDragSetsLevel() throws Exception {
        DeckMixerView v = mixer("a", "b", "c", "d", "e");
        touch(v, MotionEvent.ACTION_DOWN, 198, 180);
        touch(v, MotionEvent.ACTION_MOVE, 200, 150);
        touch(v, MotionEvent.ACTION_MOVE, 330, 100);       // yön bir kez seçilir
        assertEquals(50, v.list.scroll(), 0.01f);
        touch(v, MotionEvent.ACTION_CANCEL, 330, 100);
        assertTrue(sent.isEmpty());
        v = mixer("a", "b", "c", "d", "e");
        touch(v, MotionEvent.ACTION_DOWN, 100, 60);
        touch(v, MotionEvent.ACTION_MOVE, 130, 62);
        touch(v, MotionEvent.ACTION_MOVE, 198, 150);
        touch(v, MotionEvent.ACTION_UP, 198, 150);
        assertEquals("set:a=50", sent.get(sent.size() - 1));
        assertEquals(0, v.list.scroll(), 0);
    }

    @Test public void longPressPlaysOnlyThatApp() throws Exception {
        DeckMixerView v = mixer("a", "b");
        touch(v, MotionEvent.ACTION_DOWN, 100, 34 + 54 + 10);
        shadowOf(Looper.getMainLooper()).idleFor(Duration.ofSeconds(1));
        touch(v, MotionEvent.ACTION_UP, 100, 34 + 54 + 10);
        assertEquals(Collections.singletonList("solo:b"), sent);
        touch(v, MotionEvent.ACTION_DOWN, 58 + 280 * 0.8f, 34 + 40);   // topuzu tutmak "yalnız" sayılmaz
        shadowOf(Looper.getMainLooper()).idleFor(Duration.ofSeconds(1));
        touch(v, MotionEvent.ACTION_CANCEL, 58 + 280 * 0.8f, 34 + 40);
        assertEquals(1, sent.size());
    }
}
