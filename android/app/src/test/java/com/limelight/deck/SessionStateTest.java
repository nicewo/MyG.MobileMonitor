package com.limelight.deck;

import static org.junit.Assert.*;

import org.json.JSONObject;
import org.junit.After;
import org.junit.Test;
import org.junit.runner.RunWith;
import org.robolectric.RobolectricTestRunner;
import org.robolectric.annotation.Config;

import java.util.ArrayList;
import java.util.Arrays;
import java.util.List;

/** PC'nin yayın durumu: mesajın okunması, ekran değişiminin anlaşılması ve dinleyiciye iletilmesi. */
@Config(sdk = {33})
@RunWith(RobolectricTestRunner.class)
public class SessionStateTest {
    private static final String MIRRORED = "{\"display\":\"mirror\",\"screen\":\"D1\",\"screens\":["
            + "{\"id\":\"D1\",\"name\":\"Ekran 1\",\"primary\":true},{\"id\":\"D2\",\"name\":\"Ekran 2\",\"primary\":false}],"
            + "\"canSwitch\":true,\"audio\":\"pc\",\"audioModes\":[\"both\",\"pc\",\"yeni\"]}";
    private static final String EXTENDED = "{\"display\":\"extend\",\"screen\":null,\"screens\":[],\"canSwitch\":false}";

    private static SessionState parse(String json) throws Exception { return SessionState.parse(new JSONObject(json)); }

    @After public void tearDown() { ModeLink.setSessionListener(null); }

    @Test public void readsMessage() throws Exception {
        SessionState s = parse(MIRRORED);
        assertTrue(s.isMirrored());
        assertTrue(s.canSwitch);
        assertTrue(s.mutesTablet());
        assertEquals("Ekran 1", s.mirroredScreen().name);
        assertEquals(Arrays.asList("pc", "both"), s.audioModes);   // sabit sıra, bilinmeyen seçenek atılır
    }

    @Test public void missingFieldsMeanDefaults() throws Exception {
        SessionState s = parse(EXTENDED);
        assertFalse(s.isMirrored());
        assertNull(s.screen);
        assertNull(s.mirroredScreen());
        assertFalse(s.mutesTablet());
        assertTrue(s.audioModes.isEmpty());
        assertTrue(parse("{\"audioModes\":null}").audioModes.isEmpty());
    }

    @Test public void readsNetworkHints() throws Exception {
        SessionState s = parse("{\"addresses\":[\"192.168.1.20\",\"192.168.42.10\"],\"wifiMaxKbps\":15000}");
        assertEquals(Arrays.asList("192.168.1.20", "192.168.42.10"), s.addresses);
        assertEquals(15_000, s.wifiMaxKbps);
        assertTrue(parse(EXTENDED).addresses.isEmpty());   // eski PC
        assertEquals(0, parse(EXTENDED).wifiMaxKbps);
    }

    @Test public void displayChange() throws Exception {
        SessionState extend = parse(EXTENDED), first = parse(MIRRORED), second = parse(MIRRORED.replace("\"screen\":\"D1\"", "\"screen\":\"D2\""));
        assertFalse(SessionState.displayChanged(null, first));   // yeniden bağlanınca yazı çıkmaz
        assertFalse(SessionState.displayChanged(first, null));
        assertFalse(SessionState.displayChanged(first, first));
        assertTrue(SessionState.displayChanged(extend, first));
        assertTrue(SessionState.displayChanged(first, extend));
        assertTrue(SessionState.displayChanged(first, second));
    }

    @Test public void linkReportsStateAndLoss() throws Exception {
        List<String> log = new ArrayList<>();
        ModeLink link = new ModeLink(new ModeLink.Listener() {
            @Override public void onModeChanged(String mode, boolean open) { }
            @Override public void onModeSwitching(String target) { }
            @Override public void onModeError(String message) { }
        });
        ModeLink.setSessionListener(new ModeLink.SessionListener() {
            @Override public void onSession(SessionState s, String replyTo) { log.add(s == null ? "yok" : s.display + "/" + replyTo); }
            @Override public void onSessionError(String replyTo, String message) { log.add("!" + message); }
        });
        link.onMode("monitor", false);
        link.onSession(new JSONObject(MIRRORED), "7");
        link.onStatus("koptu", false);
        link.onStatus("Bağlanıyor…", false);
        assertFalse(link.onReplyError("8", "başka isteğin hatası"));   // mod isteği gibi işlenir
        assertEquals(Arrays.asList("mirror/7", "yok"), log);
    }
}
