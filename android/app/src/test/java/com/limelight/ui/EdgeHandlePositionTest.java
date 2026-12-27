package com.limelight.ui;

import static org.junit.Assert.*;

import org.junit.Test;

/** Kenar tutamağının yeri: kenara yapışma, sınırlar, içeri hareket ve kayıt. */
public class EdgeHandlePositionTest {
    private static final int W = 1000, H = 600, HW = 24, HH = 72;

    private static EdgeHandlePosition snap(float x, float y) { return EdgeHandlePosition.snap(x, y, W, H, HW, HH); }

    @Test public void defaultIsUpperLeft() {
        EdgeHandlePosition p = EdgeHandlePosition.DEFAULT;
        assertEquals(0, p.x(W, HW), 0);
        float top = p.y(H, HH) / H;
        assertTrue(top >= 0.15f && top <= 0.25f);
    }

    @Test public void snapsToNearestEdge() {
        assertFalse(snap(400, 100).right);
        assertTrue(snap(600, 100).right);
        assertEquals(W - HW, snap(600, 100).x(W, HW), 0);
        assertEquals(100, snap(600, 100).y(H, HH), 0.01f);
    }

    @Test public void staysInsideScreen() {
        assertEquals(0, snap(0, -50).y(H, HH), 0);
        assertEquals(H - HH, snap(0, 5000).y(H, HH), 0.01f);
        assertEquals(0, snap(0, 10).y(50, HH), 0);   // alan tutamaktan kısa
        assertEquals(0, EdgeHandlePosition.snap(0, 10, W, HH, HW, HH).fraction, 0);
    }

    @Test public void inwardDependsOnEdge() {
        EdgeHandlePosition left = new EdgeHandlePosition(false, 0), right = new EdgeHandlePosition(true, 0);
        assertTrue(left.isInward(20, 5));
        assertFalse(left.isInward(-20, 5));
        assertFalse(left.isInward(5, 20));
        assertTrue(right.isInward(-20, 5));
        assertFalse(right.isInward(20, 5));
    }

    @Test public void roundTripsAndIgnoresBrokenRecord() {
        EdgeHandlePosition p = EdgeHandlePosition.decode(new EdgeHandlePosition(true, 0.75f).encode());
        assertTrue(p.right);
        assertEquals(0.75f, p.fraction, 0);
        for (String s : new String[]{null, "", "L", "X0.5", "Rabc"}) assertSame(EdgeHandlePosition.DEFAULT, EdgeHandlePosition.decode(s));
        assertEquals(1, EdgeHandlePosition.decode("L7").fraction, 0);
        assertEquals(0, EdgeHandlePosition.decode("LNaN").fraction, 0);
    }

    @Test public void orientationsAreStoredSeparately() {
        assertNotEquals(EdgeHandlePosition.key(true), EdgeHandlePosition.key(false));
    }
}
