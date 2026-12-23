package com.limelight;

import static org.junit.Assert.*;
import static org.robolectric.Shadows.shadowOf;

import android.app.Activity;
import android.content.Context;
import android.content.Intent;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.os.Looper;
import android.view.View;
import android.widget.TextView;

import androidx.preference.PreferenceFragmentCompat;
import androidx.preference.PreferenceScreen;
import androidx.test.core.app.ApplicationProvider;

import com.limelight.nvstream.http.ComputerDetails;
import com.limelight.nvstream.http.NvApp;
import com.limelight.preferences.StreamSettings;
import com.limelight.profiles.ProfilesManager;

import org.junit.Before;
import org.junit.BeforeClass;
import org.junit.Test;
import org.junit.runner.RunWith;
import org.robolectric.Robolectric;
import org.robolectric.RobolectricTestRunner;
import org.robolectric.RuntimeEnvironment;
import org.robolectric.annotation.Config;
import org.robolectric.annotation.GraphicsMode;

import java.io.File;
import java.io.FileOutputStream;
import java.lang.reflect.Field;
import java.lang.reflect.Method;
import java.util.ArrayList;
import java.util.Arrays;

/**
 * PC'ye bağlandıktan sonraki ekran ve Ayarlar. MYG_SCREENSHOT_DIR ortam değişkeni verilirse ekranlar PNG olarak kaydedilir.
 */
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = {33}, qualifiers = "w412dp-h892dp-xxhdpi", shadows = {com.limelight.shadows.ShadowMoonBridge.class, com.limelight.shadows.ShadowGameManager.class})
@RunWith(RobolectricTestRunner.class)
public class MygScreensTest {
    private static final int MONITOR_PERM = (1 << 24) | (1 << 25) | (1 << 26);
    private static final String TABLET = "w1333dp-h800dp-land-hdpi";

    @BeforeClass
    public static void quiet() { TestLogSuppressor.install(); }

    @Before
    public void setUp() throws Exception {
        Field f = ProfilesManager.class.getDeclaredField("instance");
        f.setAccessible(true);
        f.set(null, null);
        Context c = ApplicationProvider.getApplicationContext();
        ProfilesManager.getInstance().load(c);
    }

    private static void set(Object o, String name, Object v) throws Exception {
        Field f = o.getClass().getDeclaredField(name);
        f.setAccessible(true);
        f.set(o, v);
    }

    private AppView appView(int permission, int runningId) throws Exception {
        Context c = ApplicationProvider.getApplicationContext();
        AppView a = Robolectric.buildActivity(AppView.class, new Intent(c, AppView.class)
                .putExtra(AppView.NAME_EXTRA, "ATOLYE-PC-01").putExtra(AppView.UUID_EXTRA, "u")).setup().get();
        ComputerDetails d = new ComputerDetails();
        d.uuid = "u"; d.name = "ATOLYE-PC-01";
        d.activeAddress = new ComputerDetails.AddressTuple("192.168.1.20", 47989);
        d.permission = permission; d.runningGameId = runningId;
        d.vDisplaySupported = true; d.vDisplayDriverReady = true;
        set(a, "computer", d);
        set(a, "apps", new ArrayList<>(Arrays.asList(new NvApp("Masaüstü", "a", 1, false), new NvApp("Virtual Display", "b", 2, false))));
        Method m = AppView.class.getDeclaredMethod("refresh");
        m.setAccessible(true);
        m.invoke(a);
        return a;
    }

    private static void shot(Activity a, String name) throws Exception {
        shadowOf(Looper.getMainLooper()).idle();
        String dir = System.getenv("MYG_SCREENSHOT_DIR");
        if (dir == null || dir.isEmpty()) return;
        View v = a.getWindow().getDecorView();
        Bitmap b = Bitmap.createBitmap(v.getWidth(), v.getHeight(), Bitmap.Config.ARGB_8888);
        v.draw(new Canvas(b));
        try (FileOutputStream o = new FileOutputStream(new File(dir, name + ".png"))) {
            b.compress(Bitmap.CompressFormat.PNG, 100, o);
        }
    }

    private static String text(Activity a, int id) { return ((TextView) a.findViewById(id)).getText().toString(); }

    @Test
    public void monitorModeIsDefault() throws Exception {
        AppView a = appView(MONITOR_PERM, 0);
        assertTrue(a.findViewById(R.id.mygModeMonitor).isSelected());
        assertTrue(a.findViewById(R.id.mygStartButton).isEnabled());
        assertEquals(a.getString(R.string.myg_start_monitor), text(a, R.id.mygStartButton));
        assertEquals(View.GONE, a.findViewById(R.id.mygActionNote).getVisibility());
        shot(a, "monitor");
    }

    @Test
    public void updateBannerShowsNewerAndOlderPc() throws Exception {
        AppView a = appView(MONITOR_PERM, 0);
        TextView banner = a.findViewById(R.id.mygUpdateBanner);
        assertEquals(View.GONE, banner.getVisibility());
        java.lang.reflect.Constructor<com.limelight.utils.ApkUpdater.Offer> c = com.limelight.utils.ApkUpdater.Offer.class.getDeclaredConstructor(int.class, String.class);
        c.setAccessible(true);
        boolean[] pressed = new boolean[1];
        a.bindUpdateBanner(banner, c.newInstance(BuildConfig.VERSION_CODE - 1, "1.0.0"), v -> pressed[0] = true);
        assertFalse(banner.isClickable());
        assertTrue(banner.getText().toString().contains("PC'deki uygulama eski"));
        a.bindUpdateBanner(banner, c.newInstance(BuildConfig.VERSION_CODE + 5, "1.0.60"), v -> pressed[0] = true);
        banner.performClick();
        assertTrue(pressed[0]);
        shot(a, "guncelleme");
    }

    @Test
    public void runningSessionOffersResumeAndQuit() throws Exception {
        AppView a = appView(MONITOR_PERM, 1);
        assertEquals(a.getString(R.string.myg_resume_monitor), text(a, R.id.mygStartButton));
        assertEquals(View.VISIBLE, a.findViewById(R.id.mygQuitButton).getVisibility());
        shot(a, "calisiyor");
    }

    @Test
    public void deckModeFollowsPcPermission() throws Exception {
        AppView a = appView(0, 0);
        assertTrue(a.findViewById(R.id.mygModeDeck).isSelected());
        assertTrue(a.findViewById(R.id.mygStartButton).isEnabled());
        assertEquals(View.GONE, a.findViewById(R.id.mygDisplayOptions).getVisibility());
        shot(a, "deck");
        a.findViewById(R.id.mygModeMonitor).performClick();
        assertFalse(a.findViewById(R.id.mygStartButton).isEnabled());
        assertEquals(a.getString(R.string.myg_note_pc_not_monitor), text(a, R.id.mygActionNote));
        shot(a, "izin-yok");
    }

    @Test
    @Config(qualifiers = TABLET)
    public void tabletLayout() throws Exception {
        shot(appView(MONITOR_PERM, 0), "tablet-monitor");
    }

    @Test
    public void settingsMainAndAdvanced() throws Exception { settings(""); }

    @Test
    @Config(qualifiers = TABLET)
    public void settingsOnTablet() throws Exception { settings("tablet-"); }

    private void settings(String prefix) throws Exception {
        StreamSettings a = Robolectric.buildActivity(StreamSettings.class).setup().get();
        shadowOf(Looper.getMainLooper()).idle();
        PreferenceFragmentCompat f = (PreferenceFragmentCompat) a.getSupportFragmentManager().findFragmentById(R.id.stream_settings);
        assertNotNull(f);
        shot(a, prefix + "ayarlar");
        assertNull("Kumanda ayarı kalmamalı", f.findPreference("checkbox_show_onscreen_controls"));
        PreferenceScreen adv = f.findPreference("screen_advanced");
        f.onNavigateToScreen(adv);
        assertEquals(a.getString(R.string.myg_pref_advanced), text(a, R.id.mygSettingsTitle));
        assertNotNull(f.findPreference("video_format"));
        shot(a, prefix + "gelismis");
        a.onBackPressed();
        assertFalse(a.isFinishing());
        assertEquals(a.getString(R.string.myg_settings), text(a, R.id.mygSettingsTitle));
        a.onBackPressed();
        assertTrue(a.isFinishing());
    }
}
