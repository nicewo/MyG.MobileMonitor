package com.limelight.deck;

import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.content.SharedPreferences;
import android.os.BatteryManager;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;

import com.limelight.LimeLog;

import org.json.JSONException;
import org.json.JSONObject;

/**
 * PC istediği sürece düzenli aralıkla (mod oturumunda 2 sn) batarya ölçümünü (charge.report) üretir. Root, adb ve wake lock kullanmaz.
 * Öğrenilen birim ve işaret cihazda saklanır. Tüm çağrılar ana iş parçacığındadır.
 */
final class ChargeReporter {
    static final long PERIOD_MS = 2_000;
    private static final String PREFS = "myg_charge_current", KEY_LARGEST = "largest", KEY_CHARGE_SIGN = "charge_sign", KEY_IDLE_SIGN = "idle_sign";
    private static final int MAX_MODEL = 64;

    interface Sender { void send(JSONObject report); }

    private final Context context;
    private final Sender sender;
    private final Handler handler = new Handler(Looper.getMainLooper());
    private ChargeCurrent current;
    private boolean running;
    private long period;

    private final Runnable tick = new Runnable() {
        @Override public void run() {
            if (!running) return;
            try {
                JSONObject report = read();
                if (report != null) sender.send(report);
            } catch (JSONException | RuntimeException e) {
                LimeLog.warning("Şarj ölçümü okunamadı: " + e);
            }
            if (running) handler.postDelayed(this, period);
        }
    };

    ChargeReporter(Context context, Sender sender) {
        this.context = context.getApplicationContext();
        this.sender = sender;
    }

    void start() { start(PERIOD_MS); }

    /** Çalışıyorsa yalnız aralığı değiştirir. */
    void start(long periodMs) {
        if (running && period == periodMs) return;
        period = periodMs;
        if (running) { reportNow(); return; }
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.LOLLIPOP) return;   // CURRENT_NOW API 21 ister
        SharedPreferences p = prefs();
        current = new ChargeCurrent(p.getLong(KEY_LARGEST, 0), p.getInt(KEY_CHARGE_SIGN, 0), p.getInt(KEY_IDLE_SIGN, 0));
        running = true;
        handler.post(tick);
    }

    boolean isRunning() { return running; }

    /** Çalışıyorsa sıradaki raporu beklemeden gönderir. */
    void reportNow() {
        if (!running) return;
        handler.removeCallbacks(tick);
        tick.run();
    }

    void stop() {
        running = false;
        handler.removeCallbacks(tick);
    }

    private SharedPreferences prefs() { return context.getSharedPreferences(PREFS, Context.MODE_PRIVATE); }

    /** Şu anki ölçüm; cihaz akımı vermiyorsa null. */
    private JSONObject read() throws JSONException {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.LOLLIPOP) return null;
        Intent b = context.registerReceiver(null, new IntentFilter(Intent.ACTION_BATTERY_CHANGED));
        BatteryManager bm = (BatteryManager) context.getSystemService(Context.BATTERY_SERVICE);
        if (b == null || bm == null) return null;
        int level = b.getIntExtra(BatteryManager.EXTRA_LEVEL, -1), scale = b.getIntExtra(BatteryManager.EXTRA_SCALE, 100);
        if (level < 0 || scale <= 0) return null;
        int mv = b.getIntExtra(BatteryManager.EXTRA_VOLTAGE, 0);
        if (mv >= 1 && mv <= 10) mv *= 1000;   // bazı cihazlar volt verir
        boolean plugged = b.getIntExtra(BatteryManager.EXTRA_PLUGGED, 0) != 0;
        int status = b.getIntExtra(BatteryManager.EXTRA_STATUS, BatteryManager.BATTERY_STATUS_UNKNOWN);

        Integer ma = toMa(bm.getLongProperty(BatteryManager.BATTERY_PROPERTY_CURRENT_NOW), plugged,
                status == BatteryManager.BATTERY_STATUS_CHARGING);
        if (ma == null) return null;
        return new JSONObject()
                .put("ma", ma.intValue())
                .put("mv", mv)
                .put("level", Math.round(level * 100f / scale))
                .put("plugged", plugged)
                .put("status", statusName(status, plugged))
                .put("model", model());
    }

    private Integer toMa(long raw, boolean plugged, boolean charging) {
        long largest = current.largest();
        int chargeSign = current.chargeSign(), idleSign = current.idleSign();
        Integer ma = current.toMa(raw, plugged, charging);
        boolean unitLearned = largest < ChargeCurrent.MICRO_FROM && current.largest() >= ChargeCurrent.MICRO_FROM;
        if (unitLearned || chargeSign != current.chargeSign() || idleSign != current.idleSign()) {
            prefs().edit().putLong(KEY_LARGEST, current.largest())
                    .putInt(KEY_CHARGE_SIGN, current.chargeSign()).putInt(KEY_IDLE_SIGN, current.idleSign()).apply();
        }
        return ma;
    }

    private static String statusName(int status, boolean plugged) {
        switch (status) {
            case BatteryManager.BATTERY_STATUS_CHARGING: return "charging";
            case BatteryManager.BATTERY_STATUS_DISCHARGING: return "discharging";
            case BatteryManager.BATTERY_STATUS_FULL: return "full";
            case BatteryManager.BATTERY_STATUS_NOT_CHARGING: return "not_charging";
            default: return plugged ? "not_charging" : "discharging";
        }
    }

    private static String model() {
        String m = Build.MODEL == null ? "" : Build.MODEL.trim();
        if (m.isEmpty()) return "Android";
        return m.length() > MAX_MODEL ? m.substring(0, MAX_MODEL) : m;
    }
}
