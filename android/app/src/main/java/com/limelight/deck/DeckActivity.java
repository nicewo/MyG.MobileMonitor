package com.limelight.deck;

import android.app.Activity;
import android.content.Context;
import android.content.Intent;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.os.Bundle;
import android.util.Base64;
import android.util.TypedValue;
import android.view.Gravity;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;

import androidx.core.content.ContextCompat;

import com.limelight.BuildConfig;
import com.limelight.R;
import com.limelight.binding.crypto.AndroidCryptoProvider;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.io.ByteArrayInputStream;
import java.io.File;
import java.io.FileOutputStream;
import java.nio.charset.StandardCharsets;
import java.security.cert.CertificateFactory;
import java.security.cert.X509Certificate;

/**
 * Deck ekranı (Faz 5: bağlantı ve profil). Profil PC'den gelir ve son alınan hali önbellekte tutulur; bağlantı yokken
 * salt okunur gösterilir. Widget değerleri telemetri (Faz 6) gelene kadar "veri yok" olarak gösterilir, sahte değer yoktur.
 */
public class DeckActivity extends Activity implements DeckClient.Listener {
    public static final String EXTRA_UUID = "uuid", EXTRA_NAME = "name", EXTRA_ADDRESS = "address", EXTRA_CERT = "serverCert";

    private DeckClient client;
    private TextView status;
    private LinearLayout content;
    private String uuid;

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
        status.setText(connected ? "● " + s : s);
        status.setTextColor(color(connected ? R.color.myg_blue : R.color.myg_subtext));
    }

    @Override public void onReady(JSONObject ready) { }

    @Override public void onProfile(JSONObject profile) {
        writeCache(profile);
        render(profile, false);
    }

    @Override public void onError(String code, String message) {
        status.setText("PC: " + message);
    }

    private void render(JSONObject profile, boolean fromCache) {
        content.removeAllViews();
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
            for (int j = 0; j < widgets.length(); j++) {
                JSONObject w = widgets.optJSONObject(j);
                if (w != null) content.addView(widgetCard(w));
            }
        }
    }

    private LinearLayout widgetCard(JSONObject w) {
        LinearLayout card = new LinearLayout(this);
        card.setOrientation(LinearLayout.HORIZONTAL);
        card.setGravity(Gravity.CENTER_VERTICAL);
        card.setPadding(dp(14), dp(12), dp(14), dp(12));
        GradientDrawable bg = new GradientDrawable();
        bg.setColor(color(R.color.myg_card));
        bg.setStroke(dp(1), color(R.color.myg_card_border));
        bg.setCornerRadius(dp(10));
        card.setBackground(bg);
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        lp.bottomMargin = dp(8);
        card.setLayoutParams(lp);
        String title = w.optString("title", "");
        TextView t = text(title.isEmpty() ? label(w.optString("type")) : title, 14, R.color.myg_text);
        t.setLayoutParams(new LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1));
        card.addView(t);
        card.addView(text("veri yok", 12, R.color.myg_subtext));   // telemetri Faz 6
        return card;
    }

    private static String label(String type) {
        switch (type) {
            case "cpu": return "CPU";
            case "gpu": return "GPU";
            case "ram": return "RAM";
            case "temperature": return "Sıcaklık";
            case "disk": return "Disk";
            case "network": return "Ağ";
            default: return type;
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
