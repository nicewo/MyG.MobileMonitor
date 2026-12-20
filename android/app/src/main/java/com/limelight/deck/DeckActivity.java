package com.limelight.deck;

import android.app.Activity;
import android.content.Context;
import android.content.Intent;
import android.graphics.Typeface;
import android.os.Bundle;
import android.util.Base64;
import android.util.TypedValue;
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
public class DeckActivity extends Activity implements DeckClient.Listener {
    public static final String EXTRA_UUID = "uuid", EXTRA_NAME = "name", EXTRA_ADDRESS = "address", EXTRA_CERT = "serverCert";

    private DeckClient client;
    private TextView status;
    private LinearLayout content;
    private String uuid;
    private final DeckTelemetry telemetry = new DeckTelemetry();
    private final List<DeckWidgetView> widgetViews = new ArrayList<>();
    private JSONObject currentProfile;
    private boolean currentFromCache;

    public static Intent intent(Context c, String uuid, String name, String address, X509Certificate serverCert) throws Exception {
        return new Intent(c, DeckActivity.class)
                .putExtra(EXTRA_UUID, uuid).putExtra(EXTRA_NAME, name).putExtra(EXTRA_ADDRESS, address)
                .putExtra(EXTRA_CERT, Base64.encodeToString(serverCert.getEncoded(), Base64.NO_WRAP));
    }

    @Override protected void onCreate(Bundle b) {
        super.onCreate(b);
        uuid = getIntent().getStringExtra(EXTRA_UUID);
        ScrollView scroll = new ScrollView(this);
        scroll.setBackgroundColor(color(R.color.myg_bg));
        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        int pad = dp(18);
        root.setPadding(pad, pad, pad, pad);
        scroll.addView(root);

        TextView title = text(getIntent().getStringExtra(EXTRA_NAME) + " · Deck", 20, R.color.myg_text);
        title.setTypeface(Typeface.DEFAULT_BOLD);
        root.addView(title);
        status = text("Hazırlanıyor…", 13, R.color.myg_subtext);
        status.setPadding(0, dp(4), 0, dp(12));
        root.addView(status);
        content = new LinearLayout(this);
        content.setOrientation(LinearLayout.VERTICAL);
        root.addView(content);
        setContentView(scroll);

        JSONObject cached = readCache();
        if (cached != null) render(cached, true);

        try {
            byte[] der = Base64.decode(getIntent().getStringExtra(EXTRA_CERT), Base64.NO_WRAP);
            X509Certificate cert = (X509Certificate) CertificateFactory.getInstance("X.509").generateCertificate(new ByteArrayInputStream(der));
            client = new DeckClient(getIntent().getStringExtra(EXTRA_ADDRESS), cert, new AndroidCryptoProvider(this),
                    BuildConfig.VERSION_NAME, DeckClient.screenClassOf(getResources().getConfiguration()), this);
        } catch (Exception e) {
            status.setText("Deck başlatılamadı: PC bilgisi eksik. PC ile yeniden eşleştirin.");
        }
    }

    @Override protected void onStart() { super.onStart(); if (client != null) client.start(); }
    @Override protected void onStop() { if (client != null) client.stop(); super.onStop(); }

    @Override public void onStatus(String s, boolean connected) {
        if (!connected) { telemetry.markOffline(); redrawWidgets(); }
        status.setText(connected ? "● " + s : s);
        status.setTextColor(color(connected ? R.color.myg_blue : R.color.myg_subtext));
    }

    @Override public void onReady(JSONObject ready) { }

    @Override public void onProfile(JSONObject profile) {
        writeCache(profile);
        render(profile, false);
        if (client != null) client.subscribe(DeckTelemetry.metricsForProfile(profile));
    }

    @Override public void onTelemetrySnapshot(JSONObject payload) { telemetry.applySnapshot(payload); redrawWidgets(); }
    @Override public void onTelemetryDelta(JSONObject payload) { telemetry.applyDelta(payload); redrawWidgets(); }

    private void redrawWidgets() { for (DeckWidgetView v : widgetViews) v.invalidate(); }

    @Override public void onConfigurationChanged(Configuration c) {
        super.onConfigurationChanged(c);
        if (currentProfile != null) render(currentProfile, currentFromCache);   // ekran sınıfı değişti → yerleşim değişir
    }

    @Override public void onError(String code, String message) {
        status.setText("PC: " + message);
    }

    private void render(JSONObject profile, boolean fromCache) {
        currentProfile = profile;
        currentFromCache = fromCache;
        content.removeAllViews();
        widgetViews.clear();
        JSONObject c = profile.optJSONObject("content");
        if (c == null) return;
        TextView name = text(c.optString("name") + "  ·  r" + profile.optLong("revision"), 15, R.color.myg_text);
        name.setTypeface(Typeface.DEFAULT_BOLD);
        content.addView(name);
        if (fromCache) content.addView(text("Son alınan profil · çevrimdışı, salt okunur", 12, R.color.myg_subtext));
        JSONArray pages = c.optJSONArray("pages");
        for (int i = 0; pages != null && i < pages.length(); i++) {
            JSONObject p = pages.optJSONObject(i);
            if (p == null) continue;
            TextView pt = text(p.optString("title"), 13, R.color.myg_subtext);
            pt.setPadding(0, dp(16), 0, dp(6));
            content.addView(pt);
            JSONArray widgets = p.optJSONArray("widgets");
            if (widgets == null || widgets.length() == 0) {
                content.addView(text("Bu sayfada widget yok. PC'den ya da düzenleme izni olan cihazdan eklenebilir.", 12, R.color.myg_subtext));
                continue;
            }
            content.addView(grid(p, widgets));
        }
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
        int span = 2, col = 0;   // otomatik: dikey telefonda 2, geniş ekranda 4 widget yan yana
        for (JSONObject w : byId.values()) {
            if (placed.contains(w.optString("id"))) continue;
            if (col + span > cols) { col = 0; nextRow++; }
            addWidget(grid, w, col, nextRow, span, 1);
            col += span;
        }
        return grid;
    }

    private void addWidget(DeckGridLayout grid, JSONObject w, int col, int row, int cs, int rs) {
        DeckWidgetView v = new DeckWidgetView(this, w.optString("type"), w.optString("title", ""), telemetry);
        v.setLayoutParams(new DeckGridLayout.Params(col, row, cs, rs));
        grid.addView(v);
        widgetViews.add(v);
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
