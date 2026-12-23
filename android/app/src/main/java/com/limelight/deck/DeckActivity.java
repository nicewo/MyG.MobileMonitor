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
    private final DeckClipboardView.Items clipboard = new DeckClipboardView.Items();
    private boolean clipboardWanted;
    private long lastTouch = SystemClock.uptimeMillis();
    private long dimAfterMs;
    private View dimmer;
    private boolean dimmed, wakingTouch, swipeBlocked;
    private GestureDetector swipe;
    private boolean connected, canControl;
    private long errorUntil;
    /** Saat, geri sayım ve kronometre PC'den bağımsız ilerler. */
    private final Runnable ticker = new Runnable() {
        @Override public void run() {
            if (DeckTimerView.takeFinished()) { wake(); alarm(); }
            if (dimAfterMs > 0 && !dimmed && SystemClock.uptimeMillis() - lastTouch > dimAfterMs) setDimmed(true);
            for (View v : widgetViews) if (v instanceof DeckTimerView || v instanceof DeckClockView) v.invalidate();
            if (errorUntil != 0 && SystemClock.uptimeMillis() > errorUntil) { errorUntil = 0; showStatus(); }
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
        if (action == MotionEvent.ACTION_DOWN) {
            wakingTouch = dimmed;                       // karanlıkta ilk dokunuş yalnız uyandırır, düğmeye basmaz
            swipeBlocked = touches(e, DeckSliderView.class) || touches(e, HorizontalScrollView.class);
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
        JSONObject c = currentProfile == null ? null : currentProfile.optJSONObject("content");
        JSONArray pages = c == null ? null : c.optJSONArray("pages");
        for (int i = 0; pages != null && i < pages.length(); i++) {
            if (!pages.optJSONObject(i).optString("id").equals(pageId)) continue;
            if (i + by < 0 || i + by >= pages.length()) return false;
            pageId = pages.optJSONObject(i + by).optString("id");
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

    @Override protected void onStart() { super.onStart(); dimAfterMs = dimMinutes(this) * 60_000; wake(); if (client != null) client.start(); handler.post(ticker); }
    @Override protected void onStop() { if (client != null) client.stop(); handler.removeCallbacks(ticker); super.onStop(); }

    @Override public void onWindowFocusChanged(boolean focused) {
        super.onWindowFocusChanged(focused);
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
        canControl = ready != null && ready.optBoolean("canControlPc");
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
        if (mayControl()) client.command(widgetId, command, value, confirmed);
    }

    private void alarm() {
        try {
            ToneGenerator tone = new ToneGenerator(AudioManager.STREAM_ALARM, 90);
            tone.startTone(ToneGenerator.TONE_CDMA_ALERT_CALL_GUARD, 1_500);
            handler.postDelayed(tone::release, 1_700);
        } catch (RuntimeException ignored) { }   // ses aygıtı meşgulse yalnız görsel uyarı kalır
    }

    @Override public void onClipboard(JSONObject payload) { clipboard.apply(payload); redrawWidgets(); }

    @Override public void onShortcuts(JSONObject payload) {
        shortcuts.apply(payload);
        if (currentProfile != null) render(currentProfile, currentFromCache);
    }

    @Override public void onProfile(JSONObject profile) {
        writeCache(profile);
        render(profile, false);
        if (client != null && DeckShortcuts.usedIn(profile)) client.requestShortcuts();
    }

    @Override public void onTelemetrySnapshot(JSONObject payload) { telemetry.applySnapshot(payload); redrawWidgets(); }
    @Override public void onTelemetryDelta(JSONObject payload) { telemetry.applyDelta(payload); redrawWidgets(); }

    private void redrawWidgets() { for (View v : widgetViews) v.invalidate(); }

    @Override public void onConfigurationChanged(Configuration c) {
        super.onConfigurationChanged(c);
        if (currentProfile != null) render(currentProfile, currentFromCache);   // ekran sınıfı değişti → yerleşim değişir
    }

    @Override public void onError(String code, String message) {
        showError(message);
    }

    private void render(JSONObject profile, boolean fromCache) {
        currentProfile = profile;
        currentFromCache = fromCache;
        content.removeAllViews();
        grid = null;
        boolean hadClipboard = clipboardWanted;
        clipboardWanted = false;
        if (tabRow != null) head.removeView(tabRow);
        tabRow = null;
        widgetViews.clear();
        JSONObject c = profile.optJSONObject("content");
        if (c == null) return;
        JSONArray pages = c.optJSONArray("pages");
        if (pages == null || pages.length() == 0) return;
        JSONObject page = pages.optJSONObject(0);
        for (int i = 1; i < pages.length(); i++) if (pages.optJSONObject(i).optString("id").equals(pageId)) page = pages.optJSONObject(i);
        pageId = page.optString("id");

        // Yatay telefonda yükseklik az: sekmeler başlıkla aynı satırda durur
        boolean low = getResources().getConfiguration().screenHeightDp < 480;
        head.setPadding(0, 0, 0, low ? dp(10) : 0);
        if (pages.length() > 1) {
            View t = tabs(pages, low);
            if (low) { tabRow = t; head.addView(t, 1); } else content.addView(t);
        }
        if (fromCache && !connected) content.addView(text("Çevrimdışı: son alınan panel gösteriliyor", 12, R.color.myg_subtext));
        JSONArray widgets = page.optJSONArray("widgets");
        if (widgets == null || widgets.length() == 0)
            content.addView(text("Bu sayfa boş. PC'de \"Deck panelini düzenle\" ile widget ekleyebilirsin.", 13, R.color.myg_subtext));
        else {
            grid = grid(page, widgets);
            content.addView(grid);
            scroll.post(this::fitGrid);
        }
        if (client != null && !fromCache) {
            client.subscribe(DeckTelemetry.metricsForPage(page));   // yalnız görünen sayfa
            if (clipboardWanted || hadClipboard) client.subscribeClipboard(clipboardWanted);
        }
    }

    private View tabs(JSONArray pages, boolean inHeader) {
        LinearLayout row = new LinearLayout(this);
        for (int i = 0; i < pages.length(); i++) {
            JSONObject p = pages.optJSONObject(i);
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
            t.setOnClickListener(v -> { pageId = id; render(currentProfile, currentFromCache); });
            LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(LinearLayout.LayoutParams.WRAP_CONTENT, LinearLayout.LayoutParams.WRAP_CONTENT);
            lp.setMarginEnd(dp(8));
            row.addView(t, lp);
        }
        HorizontalScrollView hs = new HorizontalScrollView(this);
        hs.setHorizontalScrollBarEnabled(false);
        if (inHeader) hs.setPadding(dp(14), 0, 0, 0); else hs.setPadding(0, dp(10), 0, dp(10));
        hs.addView(row);
        return hs;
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
        widgetViews.add(v);
    }

    /** PC'deki DeckWidgetTypes.DefaultSpan ile aynı. */
    static int defaultSpan(String type) {
        switch (type) {
            case "action": case "mic": return 1;
            case "media": case "volume": case "brightness": return 4;
            case "clipboard": return 8;
            default: return 2;
        }
    }

    /** PC'deki DeckWidgetTypes.Rows ile aynı. */
    static int rowsOf(String type, int cols) { return "clipboard".equals(type) ? cols == 4 ? 3 : 2 : 1; }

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
