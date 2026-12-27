package com.limelight.deck;

import static org.junit.Assert.*;
import static org.robolectric.Shadows.shadowOf;

import android.content.Context;
import android.content.Intent;
import android.os.BatteryManager;
import android.os.Looper;

import androidx.test.core.app.ApplicationProvider;

import org.json.JSONObject;
import org.junit.Test;
import org.junit.runner.RunWith;
import org.robolectric.RobolectricTestRunner;
import org.robolectric.annotation.Config;

import java.time.Duration;
import java.util.ArrayList;
import java.util.List;

/** Rapor yalnız istenirken, 2 sn'de bir ve sözleşmedeki alanlarla üretilir. */
@Config(sdk = {33})
@RunWith(RobolectricTestRunner.class)
public class ChargeReporterTest {
    private final Context context = ApplicationProvider.getApplicationContext();
    private final List<JSONObject> sent = new ArrayList<>();
    private final ChargeReporter reporter = new ChargeReporter(context, sent::add);

    @SuppressWarnings("deprecation")
    private void battery(long raw, int status, int plugged) {
        context.sendStickyBroadcast(new Intent(Intent.ACTION_BATTERY_CHANGED)
                .putExtra(BatteryManager.EXTRA_LEVEL, 40).putExtra(BatteryManager.EXTRA_SCALE, 50)
                .putExtra(BatteryManager.EXTRA_VOLTAGE, 4100)
                .putExtra(BatteryManager.EXTRA_STATUS, status).putExtra(BatteryManager.EXTRA_PLUGGED, plugged));
        shadowOf((BatteryManager) context.getSystemService(Context.BATTERY_SERVICE))
                .setLongProperty(BatteryManager.BATTERY_PROPERTY_CURRENT_NOW, raw);
    }

    private static void pass(long ms) { shadowOf(Looper.getMainLooper()).idleFor(Duration.ofMillis(ms)); }

    @Test public void reportsEveryTwoSecondsUntilStopped() throws Exception {
        battery(-2_000_000, BatteryManager.BATTERY_STATUS_CHARGING, BatteryManager.BATTERY_PLUGGED_USB);
        pass(5_000);
        assertEquals(0, sent.size());   // PC istemedi
        reporter.start();
        reporter.start();
        pass(4_000);
        assertEquals(3, sent.size());   // 0, 2 ve 4. sn
        JSONObject r = sent.get(0);
        assertEquals(6, r.length());
        assertEquals(2000, r.getInt("ma"));
        assertEquals(4100, r.getInt("mv"));
        assertEquals(80, r.getInt("level"));
        assertTrue(r.getBoolean("plugged"));
        assertEquals("charging", r.getString("status"));
        assertFalse(r.getString("model").isEmpty());
        reporter.stop();
        pass(10_000);
        assertEquals(3, sent.size());
    }

    @Test public void unsupportedCurrentSendsNothing() {
        battery(Long.MIN_VALUE, BatteryManager.BATTERY_STATUS_CHARGING, BatteryManager.BATTERY_PLUGGED_USB);
        reporter.start();
        pass(4_000);
        reporter.stop();
        assertEquals(0, sent.size());
    }

    @Test public void learnedSignSurvivesRestart() throws Exception {
        battery(-2_000_000, BatteryManager.BATTERY_STATUS_CHARGING, BatteryManager.BATTERY_PLUGGED_AC);
        reporter.start();
        pass(8_000);   // güçlü şarjda 5 ölçüm
        reporter.stop();
        sent.clear();
        battery(300_000, BatteryManager.BATTERY_STATUS_CHARGING, BatteryManager.BATTERY_PLUGGED_USB);
        ChargeReporter next = new ChargeReporter(context, sent::add);
        next.start();
        pass(0);
        next.stop();
        assertEquals(-300, sent.get(0).getInt("ma"));   // zayıf USB, batarya boşalıyor
    }

    @Test public void periodChangesAndReportNow() {
        battery(1_000_000, BatteryManager.BATTERY_STATUS_CHARGING, BatteryManager.BATTERY_PLUGGED_USB);
        reporter.reportNow();
        assertEquals(0, sent.size());   // çalışmıyor
        reporter.start(5_000);
        pass(5_000);
        assertEquals(2, sent.size());
        reporter.start(15_000);
        assertEquals(3, sent.size());
        pass(14_000);
        assertEquals(3, sent.size());
        reporter.reportNow();
        pass(14_000);
        assertEquals(4, sent.size());
        pass(1_000);
        assertEquals(5, sent.size());
        reporter.stop();
    }
}
