package com.limelight.utils;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.ActivityNotFoundException;
import android.content.Intent;
import android.net.Uri;
import android.os.Build;
import android.provider.Settings;
import android.widget.Toast;

import androidx.core.content.FileProvider;

import com.limelight.BuildConfig;
import com.limelight.LimeLog;
import com.limelight.R;

import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.util.HashMap;
import java.util.Map;

/**
 * Tablet uygulamasını bağlandığı PC'deki MyG MobileMonitor ile aynı sürümde tutar.
 * PC uygulaması kendi paketindeki APK'yı QR sunucusunda (:47995) sunar:
 *   /surum                  → {"versionCode":N,"versionName":"1.0.N"}
 *   /MyG.MobileMonitor.apk  → APK
 * PC listesinde, bağlantı ekranında ve Deck'te sorulur (Wi-Fi ve USB fark etmez); PC'deki sürüm yeniyse kullanıcıya önerilir,
 * APK PC'den iner (internet gerekmez) ve Android'in kurulum ekranı açılır.
 * Android yalnızca aynı imzalı APK'yı güncelleme olarak kabul eder, bu yüzden düz HTTP sorun değil.
 */
public final class ApkUpdater {
    private static final int PORT = 47995;
    private static final long RECHECK_MS = 60 * 1000L;   // PC bu arada güncellenmiş olabilir; istek birkaç bayt

    private static final Map<String, Long> lastCheck = new HashMap<>();
    private static int declinedCode = -1;      // "Sonra" denen sürüm: bu oturumda tekrar sorma
    private static boolean busy = false;        // diyalog açık ya da indirme sürüyor

    /** PC'deki paketin sürümü. */
    public static final class Offer {
        public final int code; public final String name;
        Offer(int code, String name) { this.code = code; this.name = name; }
        public boolean isNewer() { return code > BuildConfig.VERSION_CODE; }
        public boolean isOlder() { return code < BuildConfig.VERSION_CODE; }
    }
    private static final Map<String, Offer> offers = new HashMap<>();

    /** Son öğrenilen PC sürümü; sorulmadıysa ya da PC desteklemiyorsa null. */
    public static synchronized Offer offerOf(String host) { return host == null ? null : offers.get(host); }

    /** PC'ye yeni bağlanıldı (PC uygulaması güncellenip yeniden başlamış olabilir): sonraki sorguyu bekletme. */
    public static synchronized void forget(String host) { lastCheck.remove(host); }

    /** Kullanıcı şeritteki "Güncelle"ye bastı. */
    public static void updateNow(Activity activity, String host) {
        synchronized (ApkUpdater.class) {
            if (busy) return;
            busy = true;
        }
        startUpdate(activity, host);
    }

    private ApkUpdater() {}

    public static void check(Activity activity, String host) { check(activity, host, null); }

    /** PC çevrimiçi göründüğünde çağrılır (UI thread). Ağ işi arka planda yapılır; sürüm öğrenilince onResult çalışır. */
    public static synchronized void check(final Activity activity, final String host, final Runnable onResult) {
        if (BuildConfig.DEBUG || host == null || busy) return;
        long now = System.currentTimeMillis();
        Long last = lastCheck.get(host);
        if (last != null && now - last < RECHECK_MS) return;
        lastCheck.put(host, now);

        new Thread(() -> {
            try {
                JSONObject j = new JSONObject(new String(get("http://" + hostPart(host) + ":" + PORT + "/surum", 3000), "UTF-8"));
                final int code = j.getInt("versionCode");
                final String name = j.optString("versionName", String.valueOf(code));
                synchronized (ApkUpdater.class) { offers.put(host, new Offer(code, name)); }
                if (onResult != null) activity.runOnUiThread(onResult);
                if (code <= BuildConfig.VERSION_CODE || code == declinedCode) return;
                activity.runOnUiThread(() -> prompt(activity, host, code, name));
            } catch (Exception e) {
                // MyG MobileMonitor olmayan PC (Sunshine/Apollo) ya da eski PC sürümü: sessizce geç
                LimeLog.info("ApkUpdater: " + host + " sürüm sorulamadı: " + e);
            }
        }, "ApkUpdater-check").start();
    }

    private static void prompt(final Activity activity, final String host, final int code, final String name) {
        synchronized (ApkUpdater.class) {
            if (busy || activity.isFinishing()) return;
            busy = true;
        }
        new AlertDialog.Builder(activity)
                .setTitle(R.string.apk_update_title)
                .setMessage(activity.getString(R.string.apk_update_message, name, BuildConfig.VERSION_NAME))
                .setCancelable(false)
                .setPositiveButton(R.string.apk_update_yes, (d, w) -> startUpdate(activity, host))
                .setNegativeButton(R.string.apk_update_later, (d, w) -> {
                    declinedCode = code;
                    busy = false;
                })
                .show();
    }

    private static void startUpdate(final Activity activity, final String host) {
        // Android 8+: "bilinmeyen kaynaklardan yükleme" izni uygulama başına verilir
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O &&
                !activity.getPackageManager().canRequestPackageInstalls()) {
            Toast.makeText(activity, R.string.apk_update_allow_toast, Toast.LENGTH_LONG).show();
            try {
                activity.startActivity(new Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES,
                        Uri.parse("package:" + activity.getPackageName())));
            } catch (ActivityNotFoundException ignored) {}
            synchronized (ApkUpdater.class) {
                lastCheck.remove(host);   // ayardan dönünce tekrar sorulsun
                busy = false;
            }
            return;
        }

        final AlertDialog progress = new AlertDialog.Builder(activity)
                .setTitle(R.string.apk_update_title)
                .setMessage(activity.getString(R.string.apk_update_downloading, 0))
                .setCancelable(false)
                .show();

        new Thread(() -> {
            File apk = null;
            String error = null;
            try {
                apk = download(activity, "http://" + hostPart(host) + ":" + PORT + "/MyG.MobileMonitor.apk", progress);
            } catch (Exception e) {
                error = e.getMessage();
                LimeLog.warning("ApkUpdater: indirme hatası: " + e);
            }
            final File f = apk;
            final String err = error;
            activity.runOnUiThread(() -> {
                try { progress.dismiss(); } catch (Exception ignored) {}
                synchronized (ApkUpdater.class) { busy = false; }
                if (f == null) {
                    synchronized (ApkUpdater.class) { lastCheck.remove(host); }
                    Toast.makeText(activity, activity.getString(R.string.apk_update_failed, err), Toast.LENGTH_LONG).show();
                    return;
                }
                install(activity, f);
            });
        }, "ApkUpdater-download").start();
    }

    private static File download(final Activity activity, String url, final AlertDialog progress) throws Exception {
        // API < 24: kurulum ekranı file:// ile okur, uygulamanın özel klasörüne erişemez → harici önbellek
        File dir = Build.VERSION.SDK_INT >= Build.VERSION_CODES.N ? activity.getCacheDir() : activity.getExternalCacheDir();
        if (dir == null) dir = activity.getCacheDir();
        File out = new File(dir, "MyG.MobileMonitor-update.apk");

        HttpURLConnection c = (HttpURLConnection) new URL(url).openConnection();
        c.setConnectTimeout(5000);
        c.setReadTimeout(30000);
        try {
            if (c.getResponseCode() != 200) throw new Exception("HTTP " + c.getResponseCode());
            long total = c.getContentLength();
            long done = 0;
            int lastPct = -1;
            try (InputStream in = c.getInputStream(); OutputStream os = new FileOutputStream(out)) {
                byte[] buf = new byte[64 * 1024];
                int n;
                while ((n = in.read(buf)) > 0) {
                    os.write(buf, 0, n);
                    done += n;
                    if (total > 0) {
                        final int pct = (int) (done * 100 / total);
                        if (pct != lastPct) {
                            lastPct = pct;
                            activity.runOnUiThread(() -> {
                                try { progress.setMessage(activity.getString(R.string.apk_update_downloading, pct)); }
                                catch (Exception ignored) {}
                            });
                        }
                    }
                }
            }
            if (total > 0 && done != total) throw new Exception("eksik indirme (" + done + "/" + total + ")");
        } finally {
            c.disconnect();
        }
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.N) {
            //noinspection ResultOfMethodCallIgnored
            out.setReadable(true, false);
        }
        return out;
    }

    private static void install(Activity activity, File apk) {
        Intent i = new Intent(Intent.ACTION_VIEW);
        Uri uri;
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.N) {
            uri = FileProvider.getUriForFile(activity, activity.getPackageName() + ".fileprovider", apk);
            i.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
        } else {
            uri = Uri.fromFile(apk);
        }
        i.setDataAndType(uri, "application/vnd.android.package-archive");
        i.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
        try {
            activity.startActivity(i);
        } catch (ActivityNotFoundException e) {
            Toast.makeText(activity, activity.getString(R.string.apk_update_failed, e.getMessage()), Toast.LENGTH_LONG).show();
        }
    }

    private static byte[] get(String url, int timeoutMs) throws Exception {
        HttpURLConnection c = (HttpURLConnection) new URL(url).openConnection();
        c.setConnectTimeout(timeoutMs);
        c.setReadTimeout(timeoutMs);
        try {
            if (c.getResponseCode() != 200) throw new Exception("HTTP " + c.getResponseCode());
            try (InputStream in = c.getInputStream()) {
                ByteArrayOutputStream bo = new ByteArrayOutputStream();
                byte[] buf = new byte[4096];
                int n;
                while ((n = in.read(buf)) > 0 && bo.size() < 4096) bo.write(buf, 0, n);
                return bo.toByteArray();
            }
        } finally {
            c.disconnect();
        }
    }

    /** IPv6 adresleri URL'de köşeli parantez ister. */
    private static String hostPart(String host) {
        return host.contains(":") && !host.startsWith("[") ? "[" + host + "]" : host;
    }
}
