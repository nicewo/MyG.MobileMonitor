package com.limelight.utils;

import android.app.Activity;
import android.content.Context;
import android.content.Intent;
import android.content.IntentFilter;
import android.os.BatteryManager;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;
import android.provider.Settings;
import android.view.WindowManager;
import android.widget.Toast;

import com.limelight.LimeLog;
import com.limelight.R;

import java.util.ArrayDeque;

/**
 * MyG MobileMonitor pil koruma.
 *
 * Tablet ek monitör olarak sürekli açıkken pili izler. Şarjda değilse ya da takılı şarj aleti
 * tüketime yetmiyorsa (pil takılıyken bile azalıyorsa), yalnızca yayın ekranının parlaklığını
 * kademeli olarak kısar. Sistem parlaklığına dokunmaz: uygulamadan çıkınca tabletin kendi
 * parlaklığı aynen geri gelir. Şarj yeniden yetince parlaklık yavaşça eski haline döner.
 *
 * Pil yüzdesi       Parlaklık (tabletin mevcut parlaklığından yüksek olamaz)
 *   > %40           dokunulmaz
 *   ≤ %40           %60
 *   ≤ %25           %35
 *   ≤ %15           en düşük okunabilir seviye + "pil kritik" uyarısı
 */
public class BatterySaver {
    private static final int LEVEL_LOW = 40, LEVEL_LOWER = 25, LEVEL_CRITICAL = 15;
    private static final float BRIGHT_LOW = 0.60f, BRIGHT_LOWER = 0.35f, BRIGHT_CRITICAL = 0.12f;

    private static final long TICK_MS = 20_000;          // pil kontrol aralığı
    private static final long RAMP_MS = 250;             // parlaklık geçiş adımı
    private static final float RAMP_STEP = 0.02f;
    private static final long TREND_WINDOW_MS = 10 * 60_000;
    private static final int CURRENT_THRESHOLD_MA = 50;  // bunun altındaki akım "kararsız" sayılır
    /** Bu voltajın üstünde pil fiilen dolu kabul edilir; yüzde ölçeri bozuk ROM'larda (ör. %22'de takılı) kısmayı önler. */
    private static final int FULL_VOLTAGE_MV = 4100;

    private final Activity activity;
    private final Handler handler = new Handler(Looper.getMainLooper());
    private final ArrayDeque<long[]> levelHistory = new ArrayDeque<>(); // {zaman, yüzde}
    private final ArrayDeque<Integer> currentSamples = new ArrayDeque<>();

    private boolean running;
    private float applied = -1f;      // şu an uygulanan (−1: sistem parlaklığı)
    private float target = -1f;
    private int dischargeSign = 0;    // cihazın akım işareti: şarjsızken öğrenilir (+1 / −1)
    private boolean criticalNotified;

    public BatterySaver(Activity activity) {
        this.activity = activity;
    }

    public void start() {
        if (running) return;
        running = true;
        handler.post(tick);
    }

    /** Durdurur ve parlaklığı sisteme bırakır. */
    public void stop() {
        running = false;
        handler.removeCallbacksAndMessages(null);
        target = -1f;
        apply(-1f);
    }

    private final Runnable tick = new Runnable() {
        @Override
        public void run() {
            if (!running) return;
            try {
                evaluate();
            } catch (Exception e) {
                LimeLog.warning("BatterySaver: " + e);
            }
            handler.postDelayed(this, TICK_MS);
        }
    };

    private final Runnable ramp = new Runnable() {
        @Override
        public void run() {
            if (!running) return;
            float cap = systemBrightnessFraction();
            float goal = target < 0 ? -1f : Math.min(target, cap);
            if (goal < 0) {
                // Geri açılış: tabletin parlaklığına kadar yavaşça çık, sonra sisteme bırak
                if (applied < 0) return;
                float next = applied + RAMP_STEP;
                if (next >= cap) { apply(-1f); return; }
                apply(next);
            } else {
                float cur = applied < 0 ? cap : applied;
                if (Math.abs(cur - goal) <= RAMP_STEP) { apply(goal); return; }
                apply(cur + (goal > cur ? RAMP_STEP : -RAMP_STEP));
            }
            handler.postDelayed(this, RAMP_MS);
        }
    };

    private void evaluate() {
        Intent b = activity.registerReceiver(null, new IntentFilter(Intent.ACTION_BATTERY_CHANGED));
        if (b == null) return;
        int raw = b.getIntExtra(BatteryManager.EXTRA_LEVEL, -1);
        int scale = b.getIntExtra(BatteryManager.EXTRA_SCALE, 100);
        if (raw < 0 || scale <= 0) return;
        int level = effectiveLevel(b, Math.round(raw * 100f / scale));
        int status = b.getIntExtra(BatteryManager.EXTRA_STATUS, BatteryManager.BATTERY_STATUS_UNKNOWN);
        boolean plugged = b.getIntExtra(BatteryManager.EXTRA_PLUGGED, 0) != 0;

        long now = System.currentTimeMillis();
        levelHistory.addLast(new long[]{now, level});
        while (!levelHistory.isEmpty() && now - levelHistory.peekFirst()[0] > TREND_WINDOW_MS) levelHistory.removeFirst();

        int currentMa = readCurrentMa();
        if (currentMa != Integer.MIN_VALUE) {
            currentSamples.addLast(currentMa);
            while (currentSamples.size() > 3) currentSamples.removeFirst();
            // Şarjsızken pil kesinlikle boşalıyor: cihazın akım işaretini öğren
            if (!plugged && Math.abs(currentMa) >= CURRENT_THRESHOLD_MA) dischargeSign = Integer.signum(currentMa);
        }

        boolean draining;
        if (plugged && currentSaysHolding()) {
            // Kablodan besleniyor, pil akımı ~0: ne doluyor ne boşalıyor (PC USB portu gibi). Kısmaya gerek yok.
            draining = false;
        } else if (!plugged || status == BatteryManager.BATTERY_STATUS_DISCHARGING
                || status == BatteryManager.BATTERY_STATUS_NOT_CHARGING) {
            draining = true;
        } else if (status == BatteryManager.BATTERY_STATUS_FULL) {
            draining = false;
        } else {
            // Takılı ve "şarj oluyor" görünüyor: gerçekten yetiyor mu?
            draining = levelDropped() || currentSaysDraining();
        }

        float newTarget;
        if (!draining || level > LEVEL_LOW) newTarget = -1f;
        else if (level > LEVEL_LOWER) newTarget = BRIGHT_LOW;
        else if (level > LEVEL_CRITICAL) newTarget = BRIGHT_LOWER;
        else newTarget = BRIGHT_CRITICAL;

        if (draining && level <= LEVEL_CRITICAL) {
            if (!criticalNotified) {
                criticalNotified = true;
                Toast.makeText(activity, activity.getString(R.string.battery_saver_critical_toast, level), Toast.LENGTH_LONG).show();
            }
        } else if (level > LEVEL_CRITICAL + 5) {
            criticalNotified = false;
        }

        if (newTarget != target) {
            LimeLog.info("BatterySaver: level=" + level + "% plugged=" + plugged + " draining=" + draining + " target=" + newTarget);
            target = newTarget;
            handler.removeCallbacks(ramp);
            handler.post(ramp);
        }
    }

    /** Takılıyken son 10 dakikada %2 ve üzeri düşüş. */
    private boolean levelDropped() {
        if (levelHistory.size() < 2) return false;
        long[] first = levelHistory.peekFirst(), last = levelHistory.peekLast();
        return first[1] - last[1] >= 2;
    }

    /** Son örneklerin hepsinde pil akımı eşiğin altında: pil yerinde sayıyor. */
    private boolean currentSaysHolding() {
        if (currentSamples.size() < 2) return false;
        for (int c : currentSamples) if (Math.abs(c) >= CURRENT_THRESHOLD_MA) return false;
        return true;
    }

    /** Pil voltajı tam dolu seviyedeyse yüzde ölçer ne derse desin %100 say. */
    private static int effectiveLevel(Intent b, int level) {
        int mv = b.getIntExtra(BatteryManager.EXTRA_VOLTAGE, 0);
        if (mv > 0 && mv < 100) mv *= 1000;          // bazı cihazlar volt verir
        return mv >= FULL_VOLTAGE_MV ? Math.max(level, 100) : level;
    }

    /** Akım ölçümü güvenilirse (işaret öğrenildiyse) ve son örnekler boşalma yönündeyse. */
    private boolean currentSaysDraining() {
        if (dischargeSign == 0 || currentSamples.size() < 2) return false;
        for (int c : currentSamples) {
            if (Integer.signum(c) != dischargeSign || Math.abs(c) < CURRENT_THRESHOLD_MA) return false;
        }
        return true;
    }

    /** Anlık pil akımı (mA, işareti cihaza göre değişir). Desteklenmiyorsa Integer.MIN_VALUE. */
    private int readCurrentMa() {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.LOLLIPOP) return Integer.MIN_VALUE;
        BatteryManager bm = (BatteryManager) activity.getSystemService(Context.BATTERY_SERVICE);
        if (bm == null) return Integer.MIN_VALUE;
        int v = bm.getIntProperty(BatteryManager.BATTERY_PROPERTY_CURRENT_NOW);
        if (v == Integer.MIN_VALUE || v == 0) return Integer.MIN_VALUE;
        // Çoğu cihaz µA verir; bazı eski cihazlar mA
        return Math.abs(v) > 20_000 ? v / 1000 : v;
    }

    /** Tabletin şu anki sistem parlaklığı (0..1). Otomatik parlaklıkta ya da okunamazsa 1. */
    private float systemBrightnessFraction() {
        try {
            int mode = Settings.System.getInt(activity.getContentResolver(), Settings.System.SCREEN_BRIGHTNESS_MODE);
            if (mode == Settings.System.SCREEN_BRIGHTNESS_MODE_AUTOMATIC) return 1f;
            int v = Settings.System.getInt(activity.getContentResolver(), Settings.System.SCREEN_BRIGHTNESS);
            float f = v / 255f;
            return f > 1f ? 1f : Math.max(f, 0.02f);
        } catch (Exception e) {
            return 1f;
        }
    }

    private void apply(float value) {
        if (value == applied) return;
        applied = value;
        WindowManager.LayoutParams lp = activity.getWindow().getAttributes();
        lp.screenBrightness = value < 0 ? WindowManager.LayoutParams.BRIGHTNESS_OVERRIDE_NONE : value;
        activity.getWindow().setAttributes(lp);
    }

    /** Bağlantı başında: pil kritik ve şarj yetmiyor görünüyor mu? (30 FPS kararı için) */
    public static boolean isCriticalNow(Context ctx) {
        Intent b = ctx.registerReceiver(null, new IntentFilter(Intent.ACTION_BATTERY_CHANGED));
        if (b == null) return false;
        int raw = b.getIntExtra(BatteryManager.EXTRA_LEVEL, -1);
        int scale = b.getIntExtra(BatteryManager.EXTRA_SCALE, 100);
        if (raw < 0 || scale <= 0) return false;
        int level = effectiveLevel(b, Math.round(raw * 100f / scale));
        int status = b.getIntExtra(BatteryManager.EXTRA_STATUS, BatteryManager.BATTERY_STATUS_UNKNOWN);
        return level <= LEVEL_CRITICAL && status != BatteryManager.BATTERY_STATUS_CHARGING
                && status != BatteryManager.BATTERY_STATUS_FULL;
    }
}
