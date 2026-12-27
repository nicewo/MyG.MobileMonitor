package com.limelight.deck;

import android.content.Context;
import android.content.SharedPreferences;
import android.text.TextUtils;
import android.util.Base64;

import com.limelight.nvstream.http.ComputerDetails;

import java.io.ByteArrayInputStream;
import java.security.cert.CertificateException;
import java.security.cert.CertificateFactory;
import java.security.cert.X509Certificate;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Set;

/**
 * Arka plan şarj raporunu isteyen PC: kimlik, bilinen adresler ve eşleştirmede sabitlenen sertifika.
 * PC veritabanı servisten ikinci kez açılmasın diye ayrı tutulur: {@link com.limelight.computers.ComputerDatabaseManager}
 * açılış hatasında (ör. kilit) veritabanını siler.
 */
final class ChargeLinkStore {
    private static final String PREFS = "myg_charge_link", UUID = "uuid", ADDRESSES = "addresses", CERT = "cert", PAUSED = "paused";
    private static final int MAX_ADDRESSES = 5;

    private final SharedPreferences prefs;

    ChargeLinkStore(Context c) { prefs = c.getApplicationContext().getSharedPreferences(PREFS, Context.MODE_PRIVATE); }

    String uuid() { return prefs.getString(UUID, null); }
    boolean isPc(String uuid) { return uuid != null && uuid.equalsIgnoreCase(uuid()); }

    boolean paused() { return prefs.getBoolean(PAUSED, false); }
    void setPaused(boolean paused) { if (paused != paused()) prefs.edit().putBoolean(PAUSED, paused).apply(); }

    /** En son çalışan adres başta. */
    List<String> addresses() {
        String all = prefs.getString(ADDRESSES, "");
        return all.isEmpty() ? new ArrayList<>() : new ArrayList<>(Arrays.asList(all.split("\n")));
    }

    X509Certificate cert() {
        String der = prefs.getString(CERT, null);
        if (der == null) return null;
        try {
            return (X509Certificate) CertificateFactory.getInstance("X.509")
                    .generateCertificate(new ByteArrayInputStream(Base64.decode(der, Base64.NO_WRAP)));
        } catch (CertificateException | IllegalArgumentException e) {
            return null;
        }
    }

    void save(ComputerDetails pc) throws CertificateException {
        Set<String> all = new LinkedHashSet<>();
        for (ComputerDetails.AddressTuple a : new ComputerDetails.AddressTuple[]{pc.activeAddress, pc.localAddress, pc.manualAddress, pc.ipv6Address})
            if (a != null) all.add(a.address);
        prefs.edit().putString(UUID, pc.uuid).putString(ADDRESSES, TextUtils.join("\n", all))
                .putString(CERT, Base64.encodeToString(pc.serverCert.getEncoded(), Base64.NO_WRAP))
                .putBoolean(PAUSED, false).apply();
    }

    /** PC bu adreste bulundu: bir dahaki sefere önce o denenir. */
    void setWorking(String address) {
        List<String> all = addresses();
        if (!all.isEmpty() && all.get(0).equals(address)) return;
        all.remove(address);
        all.add(0, address);
        prefs.edit().putString(ADDRESSES, TextUtils.join("\n", all.subList(0, Math.min(all.size(), MAX_ADDRESSES)))).apply();
    }

    void clear() { prefs.edit().clear().apply(); }
}
