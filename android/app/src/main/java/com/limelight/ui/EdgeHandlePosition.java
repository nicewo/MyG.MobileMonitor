package com.limelight.ui;

/** Kenar tutamağının yeri: hangi kenar ve yukarıdan ne kadar aşağıda. Oranla tutulur, böylece ekran boyu değişince de geçerlidir. */
public final class EdgeHandlePosition {
    /** Sol kenar, üstten yaklaşık %20. */
    public static final EdgeHandlePosition DEFAULT = new EdgeHandlePosition(false, 0.2f);

    public final boolean right;
    /** 0: en üst, 1: en alt. */
    public final float fraction;

    public EdgeHandlePosition(boolean right, float fraction) {
        this.right = right;
        this.fraction = fraction >= 0 ? Math.min(fraction, 1) : 0;   // NaN da 0 olur
    }

    /** Bırakılan yere en yakın kenara yapıştırır. x, y: tutamağın sol üst köşesi. */
    public static EdgeHandlePosition snap(float x, float y, int width, int height, int handleWidth, int handleHeight) {
        int travel = height - handleHeight;
        return new EdgeHandlePosition(x + handleWidth / 2f > width / 2f, travel > 0 ? y / travel : 0);
    }

    public float x(int width, int handleWidth) { return right ? Math.max(0, width - handleWidth) : 0; }
    public float y(int height, int handleHeight) { return fraction * Math.max(0, height - handleHeight); }

    /** Kenardan ekranın içine doğru, yataya yakın hareket. */
    public boolean isInward(float dx, float dy) { return (right ? -dx : dx) > Math.abs(dy); }

    public String encode() { return (right ? "R" : "L") + fraction; }

    /** Bozuk ya da boş kayıtta varsayılan yer. */
    public static EdgeHandlePosition decode(String s) {
        if (s == null || s.length() < 2 || (s.charAt(0) != 'L' && s.charAt(0) != 'R')) return DEFAULT;
        try {
            return new EdgeHandlePosition(s.charAt(0) == 'R', Float.parseFloat(s.substring(1)));
        } catch (NumberFormatException e) {
            return DEFAULT;
        }
    }

    /** Dikey ve yatay kullanımın yeri ayrı saklanır. */
    public static String key(boolean portrait) { return portrait ? "handle_portrait" : "handle_landscape"; }
}
