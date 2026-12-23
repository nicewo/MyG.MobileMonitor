package com.limelight;

import static org.junit.Assert.*;

import android.app.Activity;

import com.limelight.deck.ModeLink;

import org.junit.Test;
import org.junit.runner.RunWith;
import org.robolectric.Robolectric;
import org.robolectric.RobolectricTestRunner;
import org.robolectric.annotation.Config;

import java.util.ArrayList;
import java.util.Arrays;
import java.util.List;

/** Modun PC ile iki yönde eşitlenmesi: hangi durumda ekran kapanır, hangisinde kendiliğinden açılır. */
@Config(sdk = {33})
@RunWith(RobolectricTestRunner.class)
public class ModeLinkTest {
    private final List<String> log = new ArrayList<>();
    private final ModeLink link = new ModeLink(new ModeLink.Listener() {
        @Override public void onModeChanged(String mode, boolean open) { log.add(mode + (open ? "+aç" : "")); }
        @Override public void onModeSwitching(String target) { log.add("→" + target); }
        @Override public void onModeError(String message) { log.add("!" + message); }
    });

    private void expect(String... events) { assertEquals(Arrays.asList(events), log); log.clear(); }

    private Activity stream() {
        Activity a = Robolectric.buildActivity(Activity.class).setup().get();
        ModeLink.monitorStarted(a);
        return a;
    }

    @Test public void firstStateOnlySelectsMode() {
        link.onMode("deck", false);
        expect("deck");
        link.onMode("deck", false);   // PC'de başka ayar kaydedildi
        expect();
    }

    @Test public void pcChangeClosesStreamQuietlyAndOpensDeck() {
        link.onMode("monitor", false);
        Activity game = stream();
        link.onMode("deck", true);
        assertTrue(game.isFinishing());
        assertTrue(ModeLink.isLeavingMonitor());
        link.onMode("deck", false);
        expect("monitor", "→deck", "deck+aç");
    }

    @Test public void failedPcChangeReturnsToStream() {
        link.onMode("monitor", false);
        stream();
        link.onMode("deck", true);
        link.onMode("monitor", false);
        assertFalse(ModeLink.isLeavingMonitor());
        expect("monitor", "→deck", "monitor+aç");
    }

    @Test public void cardTapSyncsPcWithoutOpening() {
        link.onMode("monitor", false);
        link.request("deck", false);
        link.onMode("deck", true);
        link.onMode("deck", false);   // bildirim
        link.onMode("deck", false);   // isteğin yanıtı
        expect("monitor", "→deck", "→deck", "deck");
    }

    @Test public void switchButtonOpensTargetOnceEvenWithReply() {
        link.onMode("deck", false);
        link.request("monitor", true);
        link.onMode("monitor", true);
        link.onMode("monitor", false);
        link.onMode("monitor", false);
        expect("deck", "→monitor", "→monitor", "monitor+aç");
    }

    @Test public void rejectedRequestKeepsOldMode() {
        link.onMode("monitor", false);
        link.request("deck", false);
        link.onMode("deck", true);
        link.onMode("monitor", false);   // PC geri aldı; ardından hata yanıtı gelir
        link.onError("command_failed", "Paylaşım kapalı");
        expect("monitor", "→deck", "→deck", "!Paylaşım kapalı", "monitor");
    }

    @Test public void modeIsUnknownWhileDisconnected() {
        link.onMode("deck", false);
        link.onStatus("koptu", false);
        assertNull(link.mode());
        link.onMode("monitor", false);   // kopukken PC'de değişmiş
        expect("deck", "null", "monitor+aç");
    }
}
