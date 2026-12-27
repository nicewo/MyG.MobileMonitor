package com.limelight.deck;

import static org.junit.Assert.*;

import org.junit.Test;

/** Ekran ve ses isteğinin ömrü: yanıt, hata, süre dolması ve geç gelen yanıt. */
public class SessionRequestTest {
    private final SessionRequest r = new SessionRequest();

    @Test public void onlyItsOwnReplyFinishes() {
        assertTrue(r.start("1", "mirror", 0));
        assertTrue(r.isPendingFor("mirror"));
        assertFalse(r.isPendingFor("extend"));
        assertFalse(r.finish(null));   // bildirim
        assertFalse(r.finish("2"));
        assertTrue(r.isPending());
        assertTrue(r.finish("1"));
        assertFalse(r.isPending());
        assertFalse(r.isPendingFor("mirror"));
    }

    @Test public void oneAtATime() {
        assertFalse(r.start(null, "pc", 0));   // gönderilemedi
        assertFalse(r.isPending());
        assertTrue(r.start("1", "pc", 0));
        assertFalse(r.start("2", "both", 0));
        assertTrue(r.isPendingFor("pc"));
    }

    @Test public void expiresAfterFiveSecondsAndIgnoresLateReply() {
        r.start("1", "mirror", 1_000);
        assertFalse(r.expire(5_999));
        assertTrue(r.expire(6_000));
        assertFalse(r.expire(7_000));
        assertFalse(r.finish("1"));
        assertTrue(r.start("2", "mirror", 7_000));
    }
}
