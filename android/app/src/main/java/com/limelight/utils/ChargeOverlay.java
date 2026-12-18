package com.limelight.utils;

import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.SharedPreferences;
import android.os.BatteryManager;
import android.os.Handler;
import android.os.Looper;
import androidx.preference.PreferenceManager;
import android.view.View;
import android.widget.TextView;

import java.util.Locale;

/**
 * MyG şarj göstergesi: telefon şarja bağlıyken yayın ekranının sağ alt köşesinde
 * bataryaya giren gücü (W) gösterir. Oyun menüsünden göster/gizle yapılır, tercih kalıcıdır.
 */
public class ChargeOverlay {
    private static final String PREF_KEY = "myg_charge_overlay";
    private static final long PERIOD_MS = 1000;

    private final Context context;
    private final TextView view;
    private final BatteryManager batteryManager;
    private final Handler handler = new Handler(Looper.getMainLooper());
    private boolean enabled;
    private boolean running;

    private final Runnable tick = new Runnable() {
        @Override
        public void run() {
            update();
            if (running) handler.postDelayed(this, PERIOD_MS);
        }
    };

    public ChargeOverlay(Context context, TextView view) {
        this.context = context;
        this.view = view;
        this.batteryManager = (BatteryManager) context.getSystemService(Context.BATTERY_SERVICE);
        this.enabled = prefs().getBoolean(PREF_KEY, false);   // varsayılan kapalı: gösterge PC'de saatin üstünde
        view.setVisibility(View.GONE);
    }

    private SharedPreferences prefs() {
        return PreferenceManager.getDefaultSharedPreferences(context);
    }

    public boolean isEnabled() {
        return enabled;
    }

    public void toggle() {
        enabled = !enabled;
        prefs().edit().putBoolean(PREF_KEY, enabled).apply();
        if (enabled) start(); else { stop(); view.setVisibility(View.GONE); }
    }

    public void start() {
        if (!enabled || running) return;
        running = true;
        handler.post(tick);
    }

    public void stop() {
        running = false;
        handler.removeCallbacks(tick);
    }

    private void update() {
        Intent b = context.registerReceiver(null, new IntentFilter(Intent.ACTION_BATTERY_CHANGED));
        if (b == null) { view.setVisibility(View.GONE); return; }

        int plugged = b.getIntExtra(BatteryManager.EXTRA_PLUGGED, 0);
        if (plugged == 0) { view.setVisibility(View.GONE); return; }   // şarja bağlı değil: gizle

        int level = b.getIntExtra(BatteryManager.EXTRA_LEVEL, -1);
        int scale = b.getIntExtra(BatteryManager.EXTRA_SCALE, 100);
        int pct = (level >= 0 && scale > 0) ? Math.round(level * 100f / scale) : -1;
        int status = b.getIntExtra(BatteryManager.EXTRA_STATUS, BatteryManager.BATTERY_STATUS_UNKNOWN);
        double volts = b.getIntExtra(BatteryManager.EXTRA_VOLTAGE, 0) / 1000.0;

        String text;
        if (status == BatteryManager.BATTERY_STATUS_FULL) {
            text = "⚡ Dolu";
        } else {
            // CURRENT_NOW çoğu cihazda µA, bazılarında mA; işaret de üreticiye göre değişiyor
            long cur = Math.abs((long) batteryManager.getIntProperty(BatteryManager.BATTERY_PROPERTY_CURRENT_NOW));
            if (cur == Long.MIN_VALUE || cur == Integer.MAX_VALUE) cur = 0;
            double amps = cur < 20000 ? cur / 1000.0 : cur / 1_000_000.0;
            double watts = amps * volts;
            text = (watts > 0.05)
                    ? String.format(Locale.forLanguageTag("tr-TR"), "⚡ %.1f W", watts)
                    : "⚡ — W";
        }
        if (pct >= 0) text += "  %" + pct;

        view.setText(text);
        view.setVisibility(View.VISIBLE);
    }
}
