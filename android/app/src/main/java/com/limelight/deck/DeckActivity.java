package com.limelight.deck;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.Context;
import android.content.Intent;
import android.graphics.Typeface;
import android.graphics.drawable.ColorDrawable;
import android.graphics.drawable.GradientDrawable;
import android.media.AudioManager;
import android.media.ToneGenerator;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;
import android.util.Base64;
import android.util.TypedValue;
import android.view.DisplayCutout;
import android.view.GestureDetector;
import android.view.Gravity;
import android.view.MotionEvent;
import android.view.View;
import android.view.ViewGroup;
import android.view.Window;
import android.view.WindowManager;
import android.widget.FrameLayout;
import android.widget.HorizontalScrollView;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;

import androidx.core.content.ContextCompat;

import com.limelight.BuildConfig;
import com.limelight.R;
import com.limelight.binding.crypto.AndroidCryptoProvider;

import android.content.res.Configuration;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.io.ByteArrayInputStream;
import java.io.File;
import java.io.FileOutputStream;
import java.nio.charset.StandardCharsets;
import java.security.cert.CertificateFactory;
import java.security.cert.X509Certificate;
import java.util.ArrayList;
import java.util.HashSet;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.Set;

/**
 * Deck ekranı. Profil PC'den gelir ve son alınan hali önbellekte tutulur; bağlantı yokken salt okunur gösterilir.
 * Widget'lar profildeki ekran sınıfı yerleşimine göre ızgaraya dizilir (yerleşim yoksa sırayla otomatik), değerler
 * PC'deki tek toplayıcıdan abonelikle gelir. Bağlantı yokken ya da PC'de kaynak yokken "veri yok" yazılır.
 */
public class DeckActivity extends Activity implements DeckClient.Listener, DeckTile.Host {
    public static final String EXTRA_UUID = "uuid", EXTRA_NAME = "name", EXTRA_ADDRESS = "address", EXTRA_CERT = "serverCert";

    private DeckClient client;
    private TextView status;
    private LinearLayout content, root, head;
    private ScrollView scroll;
    private DeckGridLayout grid;
    private String uuid;
    private final DeckTelemetry telemetry = new DeckTelemetry();
    private final List<View> widgetViews = new ArrayList<>();
    private final DeckShortcuts shortcuts = new DeckShortcuts();
    private final Handler handler = new Handler(Looper.getMainLooper());
    private String pageId;
    private View tabRow;
    private boolean canEdit, windowFocused = true;
    private String followMode = DeckPageFollow.SUGGEST;
    private final DeckPageFollow follow = new DeckPageFollow();
    private String focusedPage, returnPage;   // PC'deki programın sayfası (geçerli sayılan); ondan önce bakılan sayfa
    private JSONObject editing;               // düzenlenen içerik kopyası; null: düzenleme kapalı
    private final Map<View, String> tileIds = new java.util.HashMap<>();
    private final DeckClipboardView.Items clipboard = new DeckClipboardView.Items();
    private boolean clipboardWanted;
    private long lastTouch = SystemClock.uptimeMillis();
    private long dimAfterMs;
    private View dimmer;
    private boolean dimmed, wakingTouch, swipeBlocked;
    private GestureDetector swipe;
    private static final int REQUEST_NOTIFICATIONS = 48;
    private boolean connected, canControl, tabletAudio;
    private String tabletRequest;             // yanıtı beklenen "sesi bu cihaza ver" komutu
    private long errorUntil;
    /** Saat, geri sayım ve kronometre PC'den bağımsız ilerler. */
    private final Runnable ticker = new Runnable() {
        @Override public void run() {
            if (DeckTimerView.takeFinished()) { wake(); alarm(); }
            if (dimAfterMs > 0 && !dimmed && SystemClock.uptimeMillis() - lastTouch > dimAfterMs) setDimmed(true);
            for (View v : widgetViews) if (v instanceof DeckTimerView || v instanceof DeckClockView) v.invalidate();
            if (errorUntil != 0 && SystemClock.uptimeMillis() > errorUntil) { errorUntil = 0; showStatus(); }
            tickFollow();
            handler.postDelayed(this, 250);
        }
    };
    private JSONObject currentProfile;
    private boolean currentFromCache;

    public static Intent intent(Context c, String uuid, String name, String address, X509Certificate serverCert) throws Exception {
        return new Intent(c, DeckActivity.class)
                .putExtra(EXTRA_UUID, uuid).putExtra(EXTRA_NAME, name).putExtra(EXTRA_ADDRESS, address)
                .putExtra(EXTRA_CERT, Base64.encodeToString(serverCert.getEncoded(), Base64.NO_WRAP));
    }

    @Override protected void onCreate(Bundle b) {
        super.onCreate(b);
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        uuid = getIntent().getStringExtra(EXTRA_UUID);
        fullScreen();
        scroll = new ScrollView(this);
        scroll.setFillViewport(true);
        scroll.setBackgroundColor(color(R.color.myg_bg));
        root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        int pad = dp(12);
        root.setPadding(pad, pad, pad, pad);
        scroll.addView(root);

        TextView title = text(getIntent().getStringExtra(EXTRA_NAME) + " · Deck", 16, R.color.myg_text);
        title.setTypeface(Typeface.DEFAULT_BOLD);
        head = new LinearLayout(this);
        head.setGravity(Gravity.CENTER_VERTICAL);
        head.addView(title);
        root.addView(head);
        ModeLink.attach(this);
        status = text("Hazırlanıyor…", 13, R.color.myg_subtext);
        status.setPadding(dp(12), 0, 0, 0);
        status.setMaxLines(2);   // yatayda başlık satırı büyüyüp yerleşimi kaydırmasın
        status.setEllipsize(android.text.TextUtils.TruncateAt.END);
        head.addView(status, new LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1));
        if (ModeLink.available()) {
            TextView toMonitor = text("Monitöre geç", 13, R.color.myg_text);
            toMonitor.setGravity(Gravity.CENTER);
            toMonitor.setMinHeight(dp(40));
            toMonitor.setPadding(dp(14), 0, dp(14), 0);
            GradientDrawable bg = new GradientDrawable();
            bg.setCornerRadius(dp(10));
            bg.setColor(color(R.color.myg_surface_elevated));
            toMonitor.setBackground(bg);
            toMonitor.setOnClickListener(v -> {
                if (ModeLink.available()) { ModeLink.switchTo(ModeLink.MONITOR); toMonitor.setText("Geçiliyor…"); toMonitor.setEnabled(false); }
                else showError("PC'ye bağlı değil");
                handler.postDelayed(() -> { toMonitor.setText("Monitöre geç"); toMonitor.setEnabled(true); }, 10_000);
            });
            head.addView(toMonitor);
        }
        content = new LinearLayout(this);
        content.setOrientation(LinearLayout.VERTICAL);
        root.addView(content);
        FrameLayout frame = new FrameLayout(this);
        frame.addView(scroll);
        dimmer = new View(this);
        dimmer.setBackgroundColor(0xB0000000);
        dimmer.setVisibility(View.GONE);
        frame.addView(dimmer);
        setContentView(frame);
        swipe = new GestureDetector(this, new GestureDetector.SimpleOnGestureListener() {
            @Override public boolean onFling(MotionEvent a, MotionEvent b, float vx, float vy) {
                if (a == null || swipeBlocked) return false;
                float dx = b.getX() - a.getX(), dy = b.getY() - a.getY();
                return Math.abs(dx) > dp(70) && Math.abs(dx) > 2 * Math.abs(dy) && Math.abs(vx) > dp(200) && turnPage(dx < 0 ? 1 : -1);
            }
        });
        // Çentik/kamera deliği: zemin altına kadar uzanır, yalnız içerik kaydırılır
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.P) scroll.setOnApplyWindowInsetsListener((v, insets) -> {
            DisplayCutout cut = insets.getDisplayCutout();
            if (cut == null) root.setPadding(pad, pad, pad, pad);
            else root.setPadding(pad + cut.getSafeInsetLeft(), Math.max(pad, cut.getSafeInsetTop() + dp(4)), pad + cut.getSafeInsetRight(), pad + cut.getSafeInsetBottom());
            return insets;
        });
        scroll.addOnLayoutChangeListener((v, l, t, r, bt, ol, ot, or, ob) -> { if (bt - t != ob - ot || r - l != or - ol) scroll.post(this::fitGrid); });

        JSONObject cached = readCache();
        if (cached != null) render(cached, true);

        try {
            byte[] der = Base64.decode(getIntent().getStringExtra(EXTRA_CERT), Base64.NO_WRAP);
            X509Certificate cert = (X509Certificate) CertificateFactory.getInstance("X.509").generateCertificate(new ByteArrayInputStream(der));
            client = new DeckClient(getIntent().getStringExtra(EXTRA_ADDRESS), cert, new AndroidCryptoProvider(this),
                    BuildConfig.VERSION_NAME, DeckClient.screenClassOf(getResources().getConfiguration()), this, DeckClient.DECK_PATH);
        } catch (Exception e) {
            status.setText("Deck başlatılamadı: PC bilgisi eksik. PC ile yeniden eşleştirin.");
        }
    }

    // ---- Sayfa kaydırma ve ekran karartma ----

    @Override public boolean dispatchTouchEvent(MotionEvent e) {
        lastTouch = SystemClock.uptimeMillis();
        int action = e.getActionMasked();
        follow.touch(action != MotionEvent.ACTION_UP && action != MotionEvent.ACTION_CANCEL, lastTouch);
        if (action == MotionEvent.ACTION_DOWN) {
            wakingTouch = dimmed;                       // karanlıkta ilk dokunuş yalnız uyandırır, düğmeye basmaz
            swipeBlocked = editing != null || touches(e, DeckSliderView.class) || touches(e, DeckMixerView.class) || touches(e, HorizontalScrollView.class);
            if (dimmed) wake();
        }
        if (wakingTouch) return true;
        if (swipe != null && swipe.onTouchEvent(e) && action == MotionEvent.ACTION_UP) e.setAction(MotionEvent.ACTION_CANCEL);   // kaydırma düğmeye basmış sayılmaz
        return super.dispatchTouchEvent(e);
    }

    private boolean touches(MotionEvent e, Class<?> type) { return hit(root, type, Math.round(e.getRawX()), Math.round(e.getRawY())); }

    private static boolean hit(View v, Class<?> type, int x, int y) {
        android.graphics.Rect r = new android.graphics.Rect();
        int[] at = new int[2];
        v.getLocationOnScreen(at);
        r.set(at[0], at[1], at[0] + v.getWidth(), at[1] + v.getHeight());
        if (!r.contains(x, y)) return false;
        if (type.isInstance(v)) return true;
        if (v instanceof ViewGroup) for (int i = 0; i < ((ViewGroup) v).getChildCount(); i++) if (hit(((ViewGroup) v).getChildAt(i), type, x, y)) return true;
        return false;
    }

    /** @return sayfa değiştiyse true; ilk/son sayfada durur */
    boolean turnPage(int by) {
        JSONArray pages = pagesOf(currentProfile);
        for (int i = 0; pages != null && i < pages.length(); i++) {
            if (!pages.optJSONObject(i).optString("id").equals(pageId)) continue;
            int to = i + by;
            while (to >= 0 && to < pages.length() && !tabVisible(pages.optJSONObject(to))) to += by;
            if (to < 0 || to >= pages.length()) return false;
            pageId = pages.optJSONObject(to).optString("id");
            follow.manual(SystemClock.uptimeMillis());
            render(currentProfile, currentFromCache);
            content.setTranslationX(by * root.getWidth() / 4f);
            content.setAlpha(0.3f);
            content.animate().translationX(0).alpha(1).setDuration(160).start();
            return true;
        }
        return false;
    }

    private void wake() {
        lastTouch = SystemClock.uptimeMillis();
        if (dimmed) setDimmed(false);
    }

    void setDimmed(boolean on) {
        dimmed = on;
        dimmer.setVisibility(on ? View.VISIBLE : View.GONE);
        WindowManager.LayoutParams lp = getWindow().getAttributes();
        lp.screenBrightness = on ? 0.01f : WindowManager.LayoutParams.BRIGHTNESS_OVERRIDE_NONE;
        getWindow().setAttributes(lp);
    }

    private static long dimMinutes(Context c) {
        try { return Long.parseLong(androidx.preference.PreferenceManager.getDefaultSharedPreferences(c).getString("list_deck_dim", "5")); }
        catch (NumberFormatException e) { return 5; }
    }

    @Override protected void onStart() { super.onStart(); dimAfterMs = dimMinutes(this) * 60_000;
        followMode = followMode(this); wake(); if (client != null) client.start(); handler.post(ticker); }
    @Override protected void onStop() { if (client != null) client.stop(); handler.removeCallbacks(ticker); super.onStop(); }

    @Override public void onWindowFocusChanged(boolean focused) {
        super.onWindowFocusChanged(focused);
        if (focused && !windowFocused) follow.touch(false, SystemClock.uptimeMillis());   // pencereyle uğraşmak da dokunmadır
        windowFocused = focused;
        if (focused) fullScreen();
    }

    /** Sistem çubukları gizlenir ve yerleri panele verilir; LAYOUT_* bayrakları olmazsa kenarlarda boş şerit kalır. */
    private void fullScreen() {
        Window w = getWindow();
        w.setBackgroundDrawable(new ColorDrawable(color(R.color.myg_bg)));
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.P) {
            WindowManager.LayoutParams lp = w.getAttributes();
            lp.layoutInDisplayCutoutMode = WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_SHORT_EDGES;
            w.setAttributes(lp);
        }
        w.getDecorView().setSystemUiVisibility(View.SYSTEM_UI_FLAG_IMMERSIVE_STICKY | View.SYSTEM_UI_FLAG_FULLSCREEN | View.SYSTEM_UI_FLAG_HIDE_NAVIGATION
                | View.SYSTEM_UI_FLAG_LAYOUT_STABLE | View.SYSTEM_UI_FLAG_LAYOUT_FULLSCREEN | View.SYSTEM_UI_FLAG_LAYOUT_HIDE_NAVIGATION);
    }

    /** Karolar, başlık ve sekmelerden kalan gerçek yüksekliği doldurur. */
    private void fitGrid() {
        if (grid == null || grid.getParent() == null || scroll.getHeight() == 0) return;
        grid.setTargetHeight(scroll.getHeight() - root.getPaddingBottom() - content.getTop() - grid.getTop());
    }

    @Override public void onStatus(String s, boolean nowConnected) {
        connected = nowConnected;
        errorUntil = 0;
        if (connected) { showStatus(); return; }
        telemetry.markOffline();
        clipboard.clear();
        redrawWidgets();
        status.setText(s);
        status.setTextColor(color(R.color.myg_subtext));
    }

    @Override public void onReady(JSONObject ready) {
        String address = getIntent().getStringExtra(EXTRA_ADDRESS);
        com.limelight.utils.ApkUpdater.forget(address);
        com.limelight.utils.ApkUpdater.check(this, address);   // PC'deki sürüm yeniyse önerir
        canEdit = ready != null && ready.optBoolean("canEditDeck");
        focusedPage = null;
        follow.reset();
        canControl = ready != null && ready.optBoolean("canControlPc");
        tabletAudio = ready != null && ready.optBoolean("tabletAudio");
        telemetry.deviceId = ready == null ? "" : ready.optString("deviceId");
        tabletRequest = null;
        showStatus();
    }

    private void showStatus() {
        if (!connected) return;
        status.setText(canControl ? "● Bağlı" : "● Bağlı · yalnız izleme");
        status.setTextColor(color(R.color.myg_green));
    }

    private void showError(String message) {
        status.setText(message);
        status.setTextColor(color(R.color.myg_orange));
        errorUntil = SystemClock.uptimeMillis() + 5_000;
    }

    @Override public void command(String widgetId, String command, Double value) { sendCommand(widgetId, command, value, false); }

    @Override public void confirmCommand(String widgetId, String command, String title) {
        if (!mayControl()) return;
        new AlertDialog.Builder(this).setTitle(title).setMessage("Bu işlem PC'de çalıştırılsın mı?")
                .setPositiveButton("Evet", (d, w) -> sendCommand(widgetId, command, null, true))
                .setNegativeButton("Vazgeç", null).show();
    }

    private boolean mayControl() {
        if (!connected) { showError("PC'ye bağlı değil"); return false; }
        if (!canControl) { showError("Düğmeler kapalı. PC'de cihaz ayarlarından \"PC'yi kontrol edebilir\" iznini aç."); return false; }
        return true;
    }

    private void sendCommand(String widgetId, String command, Double value, boolean confirmed) {
        if (!mayControl()) return;
        String id = client.command(widgetId, command, value, confirmed);
        if (DeckOutputList.TABLET.equals(command)) tabletRequest = id;
        else if (command != null && command.startsWith("select:")) tabletRequest = null;   // yanıt beklenirken vazgeçildi
    }

    // ---- PC sesi bu cihazda ----

    /** PC sesi bu cihaza verdi. Servis uygulama öndeyken başlatılmalı; arka plana geçildiyse PC sesi 30 sn'de geri alır. */
    @Override public void onCommandDone(String replyTo) {
        if (!replyTo.equals(tabletRequest)) return;
        tabletRequest = null;
        if (!PcAudioService.start(this, uuid, getIntent().getStringExtra(EXTRA_ADDRESS), getIntent().getStringExtra(EXTRA_CERT))) {
            showError("Ses bu cihazda başlatılamadı");
            return;
        }
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU
                && checkSelfPermission(android.Manifest.permission.POST_NOTIFICATIONS) != android.content.pm.PackageManager.PERMISSION_GRANTED)
            requestPermissions(new String[]{android.Manifest.permission.POST_NOTIFICATIONS}, REQUEST_NOTIFICATIONS);   // reddedilirse ses yine çalar
    }

    @Override public void onRequestPermissionsResult(int requestCode, String[] permissions, int[] results) {
        super.onRequestPermissionsResult(requestCode, permissions, results);
        if (requestCode == REQUEST_NOTIFICATIONS) PcAudioService.refreshNotification();
    }

    private void alarm() {
        try {
            ToneGenerator tone = new ToneGenerator(AudioManager.STREAM_ALARM, 90);
            tone.startTone(ToneGenerator.TONE_CDMA_ALERT_CALL_GUARD, 1_500);
            handler.postDelayed(tone::release, 1_700);
        } catch (RuntimeException ignored) { }   // ses aygıtı meşgulse yalnız görsel uyarı kalır
    }

    // ---- PC'deki programa göre sayfa ----

    @Override public void onPageFocus(String id) {
        follow.focus(id, SystemClock.uptimeMillis());
        tickFollow();
    }

    private void tickFollow() {
        if (currentProfile == null) return;
        long now = SystemClock.uptimeMillis();
        String program = follow.program(now);
        boolean changed = !java.util.Objects.equals(program, focusedPage);
        focusedPage = program;
        if (DeckPageFollow.AUTO.equals(followMode) && follow.due(now, editing != null || !windowFocused)) {
            if (program != null && !program.equals(pageId) && isAppPage(program)) {
                if (!isAppPage(pageId)) returnPage = pageId;
                show(program);
                return;
            }
            if (program == null && isAppPage(pageId)) { show(returnPage); return; }
        }
        if (changed && editing == null) renderTabs();   // karolar yeniden kurulmaz
    }

    /** Seçili mod; eski açık/kapalı ayarı bir kez taşınır (kapalı → Kapalı, açık → Öner). */
    public static String followMode(Context c) {
        android.content.SharedPreferences p = androidx.preference.PreferenceManager.getDefaultSharedPreferences(c);
        if (p.contains("checkbox_deck_follow_app")) {
            android.content.SharedPreferences.Editor e = p.edit();
            if (!p.getBoolean("checkbox_deck_follow_app", true)) e.putString("list_deck_follow", DeckPageFollow.OFF);
            e.remove("checkbox_deck_follow_app").apply();
        }
        return p.getString("list_deck_follow", DeckPageFollow.SUGGEST);
    }

    private void chooseFollowMode() {
        String[] values = getResources().getStringArray(R.array.myg_deck_follow_values);
        int selected = java.util.Arrays.asList(values).indexOf(followMode);
        new AlertDialog.Builder(this).setTitle(R.string.myg_deck_follow_app)
                .setSingleChoiceItems(R.array.myg_deck_follow_names, selected, (d, i) -> {
                    setFollowMode(values[i]);
                    d.dismiss();
                }).show();
    }

    private void setFollowMode(String mode) {
        followMode = mode;
        androidx.preference.PreferenceManager.getDefaultSharedPreferences(this).edit().putString("list_deck_follow", mode).apply();
        if (currentProfile != null) render(currentProfile, currentFromCache);
    }

    private void show(String id) {
        pageId = id;
        render(currentProfile, currentFromCache);
        content.setAlpha(0.3f);
        content.animate().alpha(1).setDuration(180).start();
    }

    private static boolean hasApps(JSONObject page) { JSONArray a = page == null ? null : page.optJSONArray("apps"); return a != null && a.length() > 0; }

    private boolean isAppPage(String id) {
        JSONArray pages = pagesOf(currentProfile);
        for (int i = 0; pages != null && i < pages.length(); i++) if (pages.optJSONObject(i).optString("id").equals(id)) return hasApps(pages.optJSONObject(i));
        return false;
    }

    private static JSONArray pagesOf(JSONObject profile) {
        JSONObject c = profile == null ? null : profile.optJSONObject("content");
        return c == null ? null : c.optJSONArray("pages");
    }

    /** Program sayfaları yalnız açıkken (otomatikte program öndeyken de) sekmede durur; özellik kapalıysa ya da düzenlerken hepsi görünür. */
    private boolean tabVisible(JSONObject page) {
        String id = page.optString("id");
        return DeckPageFollow.OFF.equals(followMode) || editing != null || !hasApps(page) || id.equals(pageId)
                || DeckPageFollow.AUTO.equals(followMode) && id.equals(focusedPage);
    }

    // ---- Telefonda düzenleme ----

    private void startEditing() {
        if (!connected) { showError("PC'ye bağlı değil"); return; }
        if (!canEdit) { showError("Düzenleme kapalı. PC'de cihaz ayarlarından \"Deck yerleşimini düzenleyebilir\" iznini aç."); return; }
        try { editing = new JSONObject(currentProfile.getJSONObject("content").toString()); } catch (JSONException e) { return; }
        render(currentProfile, currentFromCache);
    }

    private void finishEditing(boolean save) {
        JSONObject c = editing;
        editing = null;
        if (save && client != null && connected) client.updateProfile(currentProfile.optString("id"), currentProfile.optLong("revision"), c);
        else if (save) showError("Kaydedilemedi: PC'ye bağlı değil");
        render(currentProfile, currentFromCache);
    }

    private JSONObject editedPage() {
        JSONArray pages = editing.optJSONArray("pages");
        for (int i = 0; i < pages.length(); i++) if (pages.optJSONObject(i).optString("id").equals(pageId)) return pages.optJSONObject(i);
        return pages.optJSONObject(0);
    }

    /** Sayfanın widget'larını yeniden yazar; sıra esas alınsın diye sabit yerleşim temizlenir. */
    private void setWidgets(List<JSONObject> widgets) {
        try { editedPage().put("widgets", new JSONArray(widgets)).put("layouts", new JSONObject()); } catch (JSONException ignored) { }
        render(currentProfile, currentFromCache);
    }

    private List<JSONObject> editedWidgets() {
        List<JSONObject> l = new ArrayList<>();
        JSONArray a = editedPage().optJSONArray("widgets");
        for (int i = 0; a != null && i < a.length(); i++) l.add(a.optJSONObject(i));
        return l;
    }

    private static int indexOf(List<JSONObject> l, String id) {
        for (int i = 0; i < l.size(); i++) if (l.get(i).optString("id").equals(id)) return i;
        return -1;
    }

    private final DeckGridLayout.Editor editor = new DeckGridLayout.Editor() {
        @Override public void onMove(View tile, View before) {
            List<JSONObject> l = editedWidgets();
            int from = indexOf(l, tileIds.get(tile)), to = indexOf(l, tileIds.get(before));
            if (from < 0 || to < 0) return;
            l.add(to, l.remove(from));
            setWidgets(l);
        }
        @Override public void onDelete(View tile) {
            List<JSONObject> l = editedWidgets();
            int i = indexOf(l, tileIds.get(tile));
            if (i >= 0) { l.remove(i); setWidgets(l); }
        }
    };

    private static final String[][] WIDGETS = {
            {"clipboard", "Son kopyalananlar"}, {"mixer", "Uygulama sesleri"}, {"outputs", "Ses çıkışı"},{"media", "Çalan medya"}, {"volume", "Ses düzeyi"}, {"mic", "Mikrofon"}, {"brightness", "Ekran parlaklığı"},
            {"clock", "Saat"}, {"timer", "Geri sayım"}, {"stopwatch", "Kronometre"}, {"cpu", "CPU"}, {"gpu", "GPU"}, {"ram", "RAM"}, {"disk", "Disk hızı"}, {"network", "Ağ hızı"},
            {"storage", "Boş alan (C:)"}, {"process", "En çok CPU kullanan"}, {"uptime", "Açık kalma süresi"}, {"battery", "PC pili"}};

    private void addTile() {
        new AlertDialog.Builder(this).setTitle("Ne eklensin?").setItems(new String[]{"Widget", "Hazır düğme", "Kısayollarım"}, (d, kind) -> {
            List<String> names = new ArrayList<>(), types = new ArrayList<>(), actions = new ArrayList<>();
            if (kind == 0) for (String[] w : WIDGETS) { names.add(w[1]); types.add(w[0]); actions.add(null); }
            else if (kind == 1) for (Map.Entry<String, DeckCatalog.Action> a : DeckCatalog.ACTIONS.entrySet()) { names.add(a.getValue().title); types.add("action"); actions.add(a.getKey()); }
            else for (Map.Entry<String, DeckShortcuts.Item> s : shortcuts.all().entrySet()) { names.add(s.getValue().title); types.add("action"); actions.add(DeckShortcuts.PREFIX + s.getKey()); }
            if (names.isEmpty()) { showError("PC'de henüz kısayol yok. \"Deck panelini düzenle\"den ekleyebilirsin."); return; }
            new AlertDialog.Builder(this).setItems(names.toArray(new String[0]), (d2, i) -> {
                try {
                    List<JSONObject> l = editedWidgets();
                    if (l.size() >= 48) { showError("Bir sayfada en çok 48 widget olabilir."); return; }
                    JSONObject w = new JSONObject().put("id", "m" + java.util.UUID.randomUUID().toString().replace("-", "").substring(0, 12)).put("type", types.get(i));
                    if (actions.get(i) != null) w.put("action", actions.get(i));
                    l.add(w);
                    setWidgets(l);
                    scroll.post(() -> scroll.fullScroll(View.FOCUS_DOWN));
                } catch (JSONException ignored) { }
            }).show();
        }).show();
    }

    @Override public void onBackPressed() {
        if (editing != null) finishEditing(false); else super.onBackPressed();
    }

    @Override public void onClipboard(JSONObject payload) { clipboard.apply(payload); redrawWidgets(); }

    @Override public void onShortcuts(JSONObject payload) {
        shortcuts.apply(payload);
        if (currentProfile != null) render(currentProfile, currentFromCache);
    }

    @Override public void onProfile(JSONObject profile) {
        writeCache(profile);
        render(profile, false);
        if (client != null && (canEdit || DeckShortcuts.usedIn(profile))) client.requestShortcuts();
    }

    @Override public void onTelemetrySnapshot(JSONObject payload) { telemetry.applySnapshot(payload); redrawWidgets(); }
    @Override public void onTelemetryDelta(JSONObject payload) { telemetry.applyDelta(payload); redrawWidgets(); }

    private void redrawWidgets() { for (View v : widgetViews) v.invalidate(); }

    @Override public void onConfigurationChanged(Configuration c) {
        super.onConfigurationChanged(c);
        if (currentProfile != null) render(currentProfile, currentFromCache);   // ekran sınıfı değişti → yerleşim değişir
    }

    @Override public void onError(String code, String message) {
        if ("conflict".equals(code) && client != null) client.requestProfile();   // PC'deki güncel hali göster
        showError(message);
    }

    private void render(JSONObject profile, boolean fromCache) {
        currentProfile = profile;
        currentFromCache = fromCache;
        content.removeAllViews();
        grid = null;
        boolean hadClipboard = clipboardWanted;
        clipboardWanted = false;
        if (tabRow != null && tabRow.getParent() != null) ((ViewGroup) tabRow.getParent()).removeView(tabRow);
        tabRow = null;
        widgetViews.clear();
        JSONObject c = editing != null ? editing : profile.optJSONObject("content");
        tileIds.clear();
        if (c == null) return;
        JSONArray pages = c.optJSONArray("pages");
        if (pages == null || pages.length() == 0) return;
        JSONObject page = pages.optJSONObject(0);
        for (int i = 1; i < pages.length(); i++) if (pages.optJSONObject(i).optString("id").equals(pageId)) page = pages.optJSONObject(i);
        pageId = page.optString("id");

        // Yatay telefonda yükseklik az: sekmeler başlıkla aynı satırda durur
        boolean low = getResources().getConfiguration().screenHeightDp < 480;
        head.setPadding(0, 0, 0, low ? dp(10) : 0);
        if (pages.length() > 1 || editing != null) {
            tabRow = tabs(pages, low);
            if (low) head.addView(tabRow, 1); else content.addView(tabRow, wrap());
        }
        if (fromCache && !connected) content.addView(text("Çevrimdışı: son alınan panel gösteriliyor", 12, R.color.myg_subtext));
        JSONArray widgets = page.optJSONArray("widgets");
        if (widgets == null || widgets.length() == 0)
            content.addView(text("Bu sayfa boş. PC'de \"Deck panelini düzenle\" ile widget ekleyebilirsin.", 13, R.color.myg_subtext));
        else {
            grid = grid(page, widgets);
            content.addView(grid);
            if (editing != null) grid.setEditor(editor);
            scroll.post(this::fitGrid);
        }
        if (client != null && !fromCache) {
            List<String> metrics = new ArrayList<>(DeckTelemetry.metricsForPage(page));   // yalnız görünen sayfa
            if (!tabletAudio) metrics.remove(DeckTelemetry.TABLET_AUDIO);
            client.subscribe(metrics);
            if (clipboardWanted || hadClipboard) client.subscribeClipboard(clipboardWanted);
        }
    }

    /** Program değişince yalnız sekme satırı yenilenir. */
    private void renderTabs() {
        JSONObject c = currentProfile.optJSONObject("content");
        if (tabRow == null || c == null || c.optJSONArray("pages") == null) return;
        ViewGroup parent = (ViewGroup) tabRow.getParent();
        int at = parent.indexOfChild(tabRow);
        parent.removeViewAt(at);
        tabRow = tabs(c.optJSONArray("pages"), parent == head);
        if (parent == head) parent.addView(tabRow, at); else parent.addView(tabRow, at, wrap());
    }

    private static LinearLayout.LayoutParams wrap() {
        return new LinearLayout.LayoutParams(LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT);
    }

    /** "Öner" modunda sekmelerin yanındaki küçük düğme; öndeki programın sayfası yoksa ya da açıksa null. */
    private View suggestion(JSONArray pages) {
        if (!DeckPageFollow.SUGGEST.equals(followMode) || editing != null || focusedPage == null || focusedPage.equals(pageId)) return null;
        for (int i = 0; i < pages.length(); i++) {
            JSONObject p = pages.optJSONObject(i);
            String id = p.optString("id");
            if (!id.equals(focusedPage) || !hasApps(p)) continue;
            TextView t = chip(p.optString("title") + " ›", R.color.myg_surface_elevated, v -> {
                follow.manual(SystemClock.uptimeMillis());
                show(id);
            });
            t.setTag("deck-suggest");
            t.setSingleLine(true);
            t.setEllipsize(android.text.TextUtils.TruncateAt.END);
            t.setMaxWidth(dp(160));
            return t;
        }
        return null;
    }

    private View tabs(JSONArray pages, boolean inHeader) {
        LinearLayout row = new LinearLayout(this);
        View active = null;
        for (int i = 0; i < pages.length(); i++) {
            JSONObject p = pages.optJSONObject(i);
            if (!tabVisible(p)) continue;
            String id = p.optString("id");
            boolean on = id.equals(pageId);
            TextView t = text(p.optString("title"), 14, on ? R.color.myg_text : R.color.myg_subtext);
            if (on) t.setTypeface(Typeface.DEFAULT_BOLD);
            t.setGravity(Gravity.CENTER);
            t.setMinHeight(dp(44));
            t.setPadding(dp(18), 0, dp(18), 0);
            GradientDrawable bg = new GradientDrawable();
            bg.setCornerRadius(dp(10));
            bg.setColor(color(on ? R.color.myg_blue_pressed : R.color.myg_card));
            t.setBackground(bg);
            t.setOnClickListener(v -> { pageId = id; follow.manual(SystemClock.uptimeMillis()); render(currentProfile, currentFromCache); });
            t.setOnLongClickListener(v -> { if (editing == null) startEditing(); return true; });
            LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT);
            lp.setMarginEnd(dp(8));
            row.addView(t, lp);
            if (on) active = t;
        }
        if (editing == null) {
            row.addView(chip("Düzenle", R.color.myg_card, v -> startEditing()));
            TextView menu = chip("⋮", R.color.myg_card, v -> chooseFollowMode());
            menu.setContentDescription(getString(R.string.myg_deck_follow_app));
            row.addView(menu);
        } else {
            row.addView(chip("+ Ekle", R.color.myg_surface_elevated, v -> addTile()), 0);
            row.addView(chip("Vazgeç", R.color.myg_surface_elevated, v -> finishEditing(false)), 0);
            row.addView(chip("Kaydet", R.color.myg_green, v -> finishEditing(true)), 0);
        }
        HorizontalScrollView hs = new HorizontalScrollView(this);
        hs.setHorizontalScrollBarEnabled(false);
        if (inHeader) hs.setPadding(dp(14), 0, 0, 0); else hs.setPadding(0, dp(10), 0, dp(10));
        hs.addView(row);
        View current = active;
        if (current != null && editing == null) hs.post(() -> hs.scrollTo(Math.max(0, current.getRight() + dp(24) - hs.getWidth()), 0));   // açık sekme görünsün
        LinearLayout bar = new LinearLayout(this);
        bar.setGravity(Gravity.CENTER_VERTICAL);
        bar.addView(hs, new LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1));
        View suggest = suggestion(pages);
        if (suggest != null) bar.addView(suggest);
        return bar;
    }

    private TextView chip(String s, int bgColor, View.OnClickListener click) {
        TextView t = text(s, 13, R.color.myg_text);
        t.setGravity(Gravity.CENTER);
        t.setMinHeight(dp(44));
        t.setPadding(dp(14), 0, dp(14), 0);
        GradientDrawable bg = new GradientDrawable();
        bg.setCornerRadius(dp(10));
        bg.setColor(color(bgColor));
        t.setBackground(bg);
        t.setOnClickListener(click);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        lp.setMarginEnd(dp(8));
        t.setLayoutParams(lp);
        return t;
    }

    /** Sayfanın ızgarası: önce profildeki bu ekran sınıfının yerleşimi, yerleşimde olmayan widget'lar altına sırayla. */
    private DeckGridLayout grid(JSONObject page, JSONArray widgets) {
        String sc = DeckClient.screenClassOf(getResources().getConfiguration());
        int cols = "phonePortrait".equals(sc) ? 4 : 8;
        DeckGridLayout grid = new DeckGridLayout(this, cols);
        Map<String, JSONObject> byId = new LinkedHashMap<>();
        for (int j = 0; j < widgets.length(); j++) {
            JSONObject w = widgets.optJSONObject(j);
            if (w != null) byId.put(w.optString("id"), w);
        }
        Set<String> placed = new HashSet<>();
        int nextRow = 0;
        JSONObject layouts = page.optJSONObject("layouts");
        JSONArray placements = layouts == null ? null : layouts.optJSONArray(sc);
        for (int j = 0; placements != null && j < placements.length(); j++) {
            JSONObject pl = placements.optJSONObject(j);
            if (pl == null) continue;
            JSONObject w = byId.get(pl.optString("widgetId"));
            int col = pl.optInt("column"), row = pl.optInt("row"), cs = Math.max(1, pl.optInt("columnSpan", 1)), rs = Math.max(1, pl.optInt("rowSpan", 1));
            if (w == null || placed.contains(w.optString("id")) || col < 0 || row < 0 || col + cs > cols) continue;
            addWidget(grid, w, col, row, cs, rs);
            placed.add(w.optString("id"));
            nextRow = Math.max(nextRow, row + rs);
        }
        int col = 0, line = 1;   // otomatik: sırayla, sığmayan alta geçer (PC'deki önizlemeyle aynı kural)
        for (JSONObject w : byId.values()) {
            if (placed.contains(w.optString("id"))) continue;
            int span = Math.min(cols, Math.max(1, w.optInt("span", defaultSpan(w.optString("type")))));
            if (col + span > cols) { col = 0; nextRow += line; line = 1; }
            int rows = rowsOf(w.optString("type"), cols);
            line = Math.max(line, rows);
            addWidget(grid, w, col, nextRow, span, rows);
            col += span;
        }
        return grid;
    }

    private void addWidget(DeckGridLayout grid, JSONObject w, int col, int row, int cs, int rs) {
        View v = create(w);
        v.setLayoutParams(new DeckGridLayout.Params(col, row, cs, rs));
        grid.addView(v);
        tileIds.put(v, w.optString("id"));
        widgetViews.add(v);
    }

    /** PC'deki DeckWidgetTypes.DefaultSpan ile aynı. */
    static int defaultSpan(String type) {
        switch (type) {
            case "action": case "mic": return 1;
            case "media": case "volume": case "brightness": case "outputs": return 4;
            case "clipboard": case "mixer": return 8;
            default: return 2;
        }
    }

    /** PC'deki DeckWidgetTypes.Rows ile aynı. */
    static int rowsOf(String type, int cols) { return "clipboard".equals(type) || "mixer".equals(type) || "outputs".equals(type) ? cols == 4 ? 3 : 2 : 1; }

    private View create(JSONObject w) {
        String id = w.optString("id"), type = w.optString("type"), title = w.isNull("title") ? "" : w.optString("title");
        switch (type) {
            case "action": {
                String action = w.optString("action");
                return new DeckButtonView(this, id, action, title, shortcuts.find(action), telemetry, this);
            }
            case "mic": return new DeckButtonView(this, id, null, title, null, telemetry, this);
            case "media": return new DeckMediaView(this, id, telemetry, this);
            case "volume": case "brightness": return new DeckSliderView(this, id, type, title, telemetry, this);
            case "timer": return new DeckTimerView(this, uuid, id, title, w.optInt("minutes", 25), this);
            case "stopwatch": return new DeckTimerView(this, uuid, id, title, 0, this);
            case "clipboard":
                clipboardWanted = true;
                return new DeckClipboardView(this, id, title, clipboard, this);
            case "mixer": return new DeckMixerView(this, id, title, telemetry, this);
            case "outputs": return new DeckOutputsView(this, id, title, telemetry, this);
            case "clock": return new DeckClockView(this, id, this);
            default: return new DeckWidgetView(this, type, title, telemetry);
        }
    }

    private File cacheFile() { return new File(new File(getFilesDir(), "deck"), uuid + ".json"); }

    private JSONObject readCache() {
        if (uuid == null) return null;
        File f = cacheFile();
        if (!f.exists()) return null;
        try {
            byte[] data = new byte[(int) Math.min(f.length(), 2 * 1024 * 1024)];
            try (java.io.FileInputStream in = new java.io.FileInputStream(f)) {
                int n = 0, r;
                while (n < data.length && (r = in.read(data, n, data.length - n)) > 0) n += r;
                return new JSONObject(new String(data, 0, n, StandardCharsets.UTF_8));
            }
        } catch (Exception e) {
            return null;
        }
    }

    private void writeCache(JSONObject profile) {
        if (uuid == null) return;
        File f = cacheFile();
        File tmp = new File(f.getPath() + ".tmp");
        //noinspection ResultOfMethodCallIgnored
        f.getParentFile().mkdirs();
        try (FileOutputStream out = new FileOutputStream(tmp)) {
            out.write(profile.toString().getBytes(StandardCharsets.UTF_8));
        } catch (Exception e) {
            return;
        }
        //noinspection ResultOfMethodCallIgnored
        tmp.renameTo(f);
    }

    private TextView text(String s, int sp, int colorRes) {
        TextView t = new TextView(this);
        t.setText(s);
        t.setTextSize(TypedValue.COMPLEX_UNIT_SP, sp);
        t.setTextColor(color(colorRes));
        return t;
    }

    private int color(int res) { return ContextCompat.getColor(this, res); }
    private int dp(int v) { return Math.round(v * getResources().getDisplayMetrics().density); }
}
