package com.limelight.deck;

import android.content.Context;
import android.text.TextUtils;

import java.util.ArrayList;
import java.util.Arrays;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Set;

/** PC'nin bildirdiği yerel adresler ({@code session.state}), sonraki bağlantılar için saklanır. Yalnız ipucudur; PC'yi sertifikası doğrular. */
public final class PcAddresses {
    public static final int MAX = 8;
    private static final String PREFS = "myg_link";

    private PcAddresses() { }

    public static List<String> load(Context c, String uuid) {
        String saved = uuid == null ? "" : c.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getString(uuid, "");
        return saved.isEmpty() ? new ArrayList<>() : Arrays.asList(saved.split(","));
    }

    public static void save(Context c, String uuid, List<String> addresses) {
        List<String> a = addresses.subList(0, Math.min(MAX, addresses.size()));
        if (uuid != null) c.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().putString(uuid, TextUtils.join(",", a)).apply();
    }

    /**
     * Denenecek adresler, yinelenmeden: önce en son çalışan.
     * @param lastGone son çalışan adres çekilen kablonun ağındaydı; sona bırakılır
     */
    static List<String> order(String last, boolean lastGone, List<String> known) {
        Set<String> all = new LinkedHashSet<>();
        if (!lastGone) all.add(last);
        for (String a : known) if (!lastGone || !a.equals(last)) all.add(a);
        all.add(last);
        all.remove(null);
        all.remove("");
        return new ArrayList<>(all);
    }
}
