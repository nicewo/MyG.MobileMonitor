package com.limelight;

import android.app.Service;
import android.content.ComponentName;
import android.content.Intent;
import android.content.ServiceConnection;
import android.content.SharedPreferences;
import android.content.res.Configuration;
import android.os.Build;
import android.os.Bundle;
import android.os.IBinder;
import android.os.SystemClock;
import android.util.DisplayMetrics;
import android.view.Display;
import android.view.View;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;

import androidx.annotation.Nullable;
import androidx.appcompat.app.AppCompatActivity;

import com.google.android.material.button.MaterialButton;
import com.google.android.material.chip.Chip;
import com.google.android.material.chip.ChipGroup;
import com.limelight.binding.crypto.AndroidCryptoProvider;
import com.limelight.computers.ComputerManagerListener;
import com.limelight.computers.ComputerManagerService;
import com.limelight.deck.ChargeLinkService;
import com.limelight.deck.ModeLink;
import com.limelight.nvstream.http.ComputerDetails;
import com.limelight.nvstream.http.NvApp;
import com.limelight.nvstream.http.NvHTTP;
import com.limelight.nvstream.http.PairingManager;
import com.limelight.preferences.PreferenceConfiguration;
import com.limelight.preferences.StreamSettings;
import com.limelight.profiles.ProfilesManager;
import com.limelight.utils.ApkUpdater;
import com.limelight.utils.CacheHelper;
import com.limelight.utils.Dialog;
import com.limelight.utils.ServerHelper;
import com.limelight.utils.ShortcutHelper;
import com.limelight.utils.SpinnerDialog;
import com.limelight.utils.UiHelper;

import org.xmlpull.v1.XmlPullParserException;

import java.io.IOException;
import java.io.StringReader;
import java.net.Inet4Address;
import java.net.InetAddress;
import java.net.InterfaceAddress;
import java.net.NetworkInterface;
import java.util.ArrayList;
import java.util.Collections;
import java.util.List;

/**
 * PC'ye bağlandıktan sonraki ekran. Kullanıcı ne yapmak istediğini seçer: Ek monitör ya da Deck paneli.
 *
 * Motorun uygulama listesi ("Masaüstü", "Virtual Display") kullanıcıya gösterilmez: PC, Monitör modundaki cihaza
 * her bağlantıda zaten sanal ekran açar (always_use_virtual_display), yani ikisi aynı sonucu verir.
 * Mod PC'de tutulur ve {@link ModeLink} ile iki yönde eşitlenir: burada seçilince PC'deki kart, PC'de seçilince bu ekran
 * değişir. PC eşitlemeyi desteklemiyorsa mod, PC'nin verdiği izinden okunur.
 */
public class AppView extends AppCompatActivity implements ModeLink.Listener {
    public final static String NAME_EXTRA = "Name";
    public final static String UUID_EXTRA = "UUID";
    public final static String NEW_PAIR_EXTRA = "NewPair";
    /** Açılışta son PC'ye kendiliğinden gelindi: PC'deki mod öğrenilince o modun ekranı açılır. */
    public final static String AUTO_OPEN_EXTRA = "AutoOpen";
    public final static String PREF_LAST_PC = "myg_last_pc", PREF_AUTO_CONNECT = "checkbox_auto_connect";

    private static final String PREF_NOTIFICATIONS_ASKED = "myg_notifications_asked";
    private static final int REQUEST_NOTIFICATIONS = 48;

    // PreferenceConfiguration / StreamSettings ile aynı anahtarlar
    private static final String PREF_RESOLUTION = "list_resolution";
    private static final String PREF_FPS = "list_fps";
    private static final String PREF_BITRATE = "seekbar_bitrate_kbps";
    private static final String PREF_AUTO_ORIENTATION = "checkbox_auto_orientation";

    private static final int PERM_LAUNCH = 1 << 26;                       // host/src/crypto.h: PERM::launch
    private static final String VIRTUAL_DISPLAY_APP = "Virtual Display";  // host/src/process.cpp
    private static final int WIDE_LAYOUT_DP = 720;

    private enum Mode { MONITOR, DECK }

    private String uuidString;
    private ShortcutHelper shortcutHelper;
    private volatile ComputerDetails computer;
    private ComputerManagerService.ApplistPoller poller;
    private ComputerManagerService.ComputerManagerBinder managerBinder;
    private List<NvApp> apps = new ArrayList<>();
    private String lastRawApplist;
    private boolean suspendUpdates;
    private boolean inForeground;
    private boolean bindingDisplayOptions;
    private PreferenceConfiguration prefConfig;

    private Mode mode = Mode.MONITOR;
    private boolean modePickedByUser;
    private static final long AUTO_OPEN_MS = 20_000;
    private ModeLink modeLink;
    private String modeLinkAddress;
    private boolean switching;
    private long autoOpenUntil;   // 0: kendiliğinden açma yok
    private boolean openOnFirstMode;
    private long settleUntil;     // yeni modun izinleri bu süre içinde gelir

    private final ServiceConnection serviceConnection = new ServiceConnection() {
        public void onServiceConnected(ComponentName className, IBinder binder) {
            final ComputerManagerService.ComputerManagerBinder localBinder =
                    ((ComputerManagerService.ComputerManagerBinder) binder);

            // Bağlayıcının hazır olmasını arayüzü bekletmeden bekle
            new Thread(() -> {
                localBinder.waitForReady();

                ComputerDetails details = localBinder.getComputer(uuidString);
                if (details == null) {
                    finish();
                    return;
                }
                computer = details;

                // Ana ekran kısayolu (kullanıcı bu PC'yi açtı)
                shortcutHelper.createAppViewShortcut(details, true, getIntent().getBooleanExtra(NEW_PAIR_EXTRA, false));
                shortcutHelper.reportComputerShortcutUsed(details);

                loadCachedAppList();
                runOnUiThread(() -> {
                    if (isFinishing() || isDestroyed()) return;
                    managerBinder = localBinder;
                    startComputerUpdates();
                    refresh();
                });
            }).start();
        }

        public void onServiceDisconnected(ComponentName className) {
            managerBinder = null;
        }
    };

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);

        // onResume ile servis bağlantısı arasındaki yarışa karşı baştan ön planda say
        inForeground = true;
        shortcutHelper = new ShortcutHelper(this);

        UiHelper.setLocale(this);
        setContentView(R.layout.activity_app_view);
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            setShouldDockBigOverlays(false);
        }
        UiHelper.notifyNewRootView(this);

        uuidString = getIntent().getStringExtra(UUID_EXTRA);
        String computerName = getIntent().getStringExtra(NAME_EXTRA);
        setTitle(computerName);
        ((TextView) findViewById(R.id.appListText)).setText(computerName);
        prefConfig = PreferenceConfiguration.readPreferences(this);
        openOnFirstMode = savedInstanceState == null && getIntent().getBooleanExtra(AUTO_OPEN_EXTRA, false);
        androidx.preference.PreferenceManager.getDefaultSharedPreferences(this).edit().putString(PREF_LAST_PC, uuidString).apply();

        findViewById(R.id.mygBack).setOnClickListener(v -> finish());
        findViewById(R.id.mygAllSettings).setOnClickListener(v -> startActivity(new Intent(this, StreamSettings.class)));
        findViewById(R.id.mygModeMonitor).setOnClickListener(v -> pickMode(Mode.MONITOR));
        findViewById(R.id.mygModeDeck).setOnClickListener(v -> pickMode(Mode.DECK));
        findViewById(R.id.mygStartButton).setOnClickListener(v -> {
            if (mode == Mode.DECK) openDeck(); else startMonitor();
        });
        findViewById(R.id.mygQuitButton).setOnClickListener(v -> quitSession());

        applyBodyOrientation(getResources().getConfiguration());
        bindDisplayOptions();
        refresh();

        bindService(new Intent(this, ComputerManagerService.class), serviceConnection, Service.BIND_AUTO_CREATE);
    }

    @Override
    protected void onResume() {
        super.onResume();

        UiHelper.showDecoderCrashDialog(this);

        inForeground = true;
        startComputerUpdates();
        bindDisplayOptions();   // Ayarlar'da değişmiş olabilir
        refresh();
        askNotificationsLater();
    }

    @Override
    protected void onStop() {
        super.onStop();
        // Üstte yayın ya da Deck varken bağlı kal; uygulama arka plana gittiyse bırak, dönünce yeniden bağlanır
        if (!ModeLink.hasScreen()) stopModeLink();
    }

    @Override
    protected void onPause() {
        super.onPause();
        inForeground = false;
        stopComputerUpdates();
    }

    @Override
    protected void onDestroy() {
        super.onDestroy();
        stopModeLink();
        SpinnerDialog.closeDialogs(this);
        Dialog.closeDialogs();
        if (managerBinder != null) {
            unbindService(serviceConnection);
        }
    }

    @Override
    public void onConfigurationChanged(Configuration newConfig) {
        super.onConfigurationChanged(newConfig);
        applyBodyOrientation(newConfig);
        bindDisplayOptions();
    }

    // ---------------- PC durumu ----------------

    private void startComputerUpdates() {
        if (managerBinder == null || !inForeground) {
            return;
        }

        managerBinder.startPolling(new ComputerManagerListener() {
            @Override
            public void notifyComputerUpdated(final ComputerDetails details) {
                if (suspendUpdates || !details.uuid.equalsIgnoreCase(uuidString)) {
                    return;
                }

                if (details.state == ComputerDetails.State.OFFLINE) {
                    closeWithMessage(R.string.lost_connection);
                    return;
                }
                if (details.state == ComputerDetails.State.ONLINE && details.pairState != PairingManager.PairState.PAIRED) {
                    runOnUiThread(() -> shortcutHelper.disableComputerShortcut(details, getString(R.string.scut_not_paired)));
                    closeWithMessage(R.string.scut_not_paired);
                    return;
                }

                if (details.rawAppList != null && !details.rawAppList.equals(lastRawApplist)) {
                    parseAppList(details.rawAppList);
                }
                runOnUiThread(AppView.this::refresh);
            }
        });

        if (poller == null) {
            poller = managerBinder.createAppListPoller(computer);
        }
        poller.start();
    }

    private void stopComputerUpdates() {
        if (poller != null) {
            poller.stop();
        }
        if (managerBinder != null) {
            managerBinder.stopPolling();
        }
    }

    private void closeWithMessage(int message) {
        runOnUiThread(() -> {
            if (isFinishing()) return;
            Toast.makeText(AppView.this, message, Toast.LENGTH_SHORT).show();
            finish();
        });
    }

    private void loadCachedAppList() {
        try {
            parseAppList(CacheHelper.readInputStreamToString(CacheHelper.openCacheFileForInput(getCacheDir(), "applist", uuidString)));
        } catch (IOException e) {
            LimeLog.info("Uygulama listesi önbellekte yok; ağdan gelecek");
        }
    }

    private void parseAppList(String raw) {
        try {
            List<NvApp> parsed = NvHTTP.getAppListByReader(new StringReader(raw));
            lastRawApplist = raw;
            runOnUiThread(() -> { apps = parsed; refresh(); });
        } catch (XmlPullParserException | IOException e) {
            LimeLog.warning("Uygulama listesi okunamadı: " + e.getMessage());
        }
    }

    // ---------------- Kullanım modu ----------------

    /** PC bu cihazı Monitör olarak kurmuş mu? İzin bilgisi gelmediyse (-1) engelleme. */
    private boolean monitorAllowed() {
        ComputerDetails c = computer;
        if (pcMode() != null && !ModeLink.MONITOR.equals(pcMode())) return false;
        return c == null || c.permission == -1 || (c.permission & PERM_LAUNCH) != 0;
    }

    /** PC'nin Deck'e izin verip vermediği ancak bağlanınca kesinleşir; Monitör modundaysa Deck kesin kapalıdır. */
    private boolean deckAllowed() {
        if (pcMode() != null) return ModeLink.DECK.equals(pcMode());
        ComputerDetails c = computer;
        return c == null || c.permission == -1 || (c.permission & PERM_LAUNCH) == 0;
    }

    private void pickMode(Mode picked) {
        modePickedByUser = true;
        mode = picked;
        openOnFirstMode = false;
        autoOpenUntil = 0;
        String target = picked == Mode.DECK ? ModeLink.DECK : ModeLink.MONITOR;
        if (pcMode() != null && !pcMode().equals(target)) modeLink.request(target, false);   // PC'deki kart da değişir
        refresh();
    }

    // ---------------- Mod eşitleme ----------------

    @Nullable private String pcMode() { return modeLink == null ? null : modeLink.mode(); }

    private void ensureModeLink(ComputerDetails c) {
        if (!inForeground || c == null || c.serverCert == null || c.activeAddress == null) return;
        if (modeLink != null && c.activeAddress.address.equals(modeLinkAddress)) return;
        stopModeLink();
        modeLinkAddress = c.activeAddress.address;
        modeLink = new ModeLink(this);
        try {
            modeLink.start(this, modeLinkAddress, c.serverCert, new AndroidCryptoProvider(this), BuildConfig.VERSION_NAME);
        } catch (Exception e) {
            LimeLog.warning("Mod eşitleme başlatılamadı: " + e.getMessage());
        }
    }

    private void stopModeLink() {
        if (modeLink != null) modeLink.stop();
        modeLink = null;
        switching = false;
    }

    @Override public void onModeSwitching(String target) {
        switching = true;
        modePickedByUser = true;
        mode = ModeLink.DECK.equals(target) ? Mode.DECK : Mode.MONITOR;
        refresh();
    }

    @Override public void onModeChanged(@Nullable String now, boolean open) {
        switching = false;
        modePickedByUser = false;
        settleUntil = SystemClock.elapsedRealtime() + AUTO_OPEN_MS;
        if (openOnFirstMode && now != null) { openOnFirstMode = false; open = true; }
        autoOpenUntil = open ? SystemClock.elapsedRealtime() + AUTO_OPEN_MS : 0;
        if (poller != null && inForeground) poller.pollNow();   // yeni izinler ve uygulama listesi
        refresh();
    }

    @Override public void onLinked() {
        ApkUpdater.forget(modeLinkAddress);   // PC uygulaması güncellenip yeniden açılmış olabilir
        checkAppUpdate();
    }

    @Override public void onChargeSubscribe(boolean enabled, boolean background) {
        ChargeLinkService.onModeSubscribe(this, computer, enabled, background);
        askNotificationsLater();
    }

    /** Şarj servisinin bildirimi için izin bir kez istenir; verilmese de servis çalışır. Yayın ya da Deck açılıyorsa sonraya kalır. */
    private void askNotificationsLater() {
        View root = findViewById(R.id.mygModeMonitor);
        root.removeCallbacks(askNotifications);
        root.postDelayed(askNotifications, 1_500);
    }

    private final Runnable askNotifications = () -> {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.TIRAMISU || !inForeground || isFinishing() || switching || autoOpenUntil != 0
                || ModeLink.hasScreen() || !ChargeLinkService.isWanted(this)
                || checkSelfPermission(android.Manifest.permission.POST_NOTIFICATIONS) == android.content.pm.PackageManager.PERMISSION_GRANTED) return;
        SharedPreferences p = androidx.preference.PreferenceManager.getDefaultSharedPreferences(this);
        if (p.getBoolean(PREF_NOTIFICATIONS_ASKED, false)) return;
        p.edit().putBoolean(PREF_NOTIFICATIONS_ASKED, true).apply();
        requestPermissions(new String[]{android.Manifest.permission.POST_NOTIFICATIONS}, REQUEST_NOTIFICATIONS);
    };

    @Override
    public void onRequestPermissionsResult(int code, @androidx.annotation.NonNull String[] permissions, @androidx.annotation.NonNull int[] results) {
        super.onRequestPermissionsResult(code, permissions, results);
        if (code == REQUEST_NOTIFICATIONS) ChargeLinkService.refreshNotification();
    }

    /** Sürüm sorusu PC ile aynı bağlantıdan gider: Wi-Fi'de de USB'de de çalışır. "Sonra" denirse şerit kalır. */
    private void checkAppUpdate() {
        ComputerDetails c = computer;
        if (c == null || c.activeAddress == null) return;
        String host = c.activeAddress.address;
        if (inForeground) ApkUpdater.check(this, host, this::showUpdateBanner);
        showUpdateBanner();
    }

    private void showUpdateBanner() {
        TextView banner = findViewById(R.id.mygUpdateBanner);
        ComputerDetails c = computer;
        if (banner == null || c == null || c.activeAddress == null) return;
        String host = c.activeAddress.address;
        bindUpdateBanner(banner, ApkUpdater.offerOf(host), v -> ApkUpdater.updateNow(this, host));
    }

    void bindUpdateBanner(TextView banner, @Nullable ApkUpdater.Offer offer, View.OnClickListener update) {
        boolean newer = offer != null && offer.isNewer(), older = offer != null && offer.isOlder();
        banner.setVisibility(newer || older ? View.VISIBLE : View.GONE);
        if (newer) banner.setText(getString(R.string.myg_update_ready, offer.name));
        else if (older) banner.setText(getString(R.string.myg_update_pc_old, offer.name, BuildConfig.VERSION_NAME));
        banner.setOnClickListener(newer ? update : null);
        banner.setClickable(newer);
    }

    @Override public void onModeError(String message) { Toast.makeText(this, message, Toast.LENGTH_LONG).show(); }

    /** PC'de mod değişti: yeni modun ekranı hazır olur olmaz açılır. Yayın için PC'nin izni ve listesi beklenir. */
    private void autoOpen(boolean startReady) {
        if (autoOpenUntil == 0 || switching) return;
        if (SystemClock.elapsedRealtime() > autoOpenUntil) { autoOpenUntil = 0; return; }
        if (mode == Mode.DECK ? !startReady : !startReady || !inForeground) return;
        autoOpenUntil = 0;
        if (mode == Mode.DECK) openDeck(); else startMonitor();
    }

    /** Ekranın tamamını eldeki gerçek duruma göre çizer. */
    private void refresh() {
        View monitorCard = findViewById(R.id.mygModeMonitor);
        if (monitorCard == null) return;
        ComputerDetails c = computer;

        ensureModeLink(c);
        if (!BuildConfig.DEBUG) checkAppUpdate();
        String pc = pcMode();
        if (!modePickedByUser) mode = (pc != null ? ModeLink.MONITOR.equals(pc) : monitorAllowed()) ? Mode.MONITOR : Mode.DECK;
        boolean deck = mode == Mode.DECK;
        View deckCard = findViewById(R.id.mygModeDeck);
        monitorCard.setSelected(!deck);
        deckCard.setSelected(deck);
        findViewById(R.id.mygDisplayOptions).setVisibility(deck ? View.GONE : View.VISIBLE);
        findViewById(R.id.mygDeckInfo).setVisibility(deck ? View.VISIBLE : View.GONE);

        updateConnectionLine(c);

        boolean known = c != null && c.activeAddress != null;
        boolean running = known && !deck && c.runningGameId != 0;
        boolean allowed = deck ? deckAllowed() : monitorAllowed();
        boolean ready = known && (deck || running || !apps.isEmpty());

        MaterialButton start = findViewById(R.id.mygStartButton);
        start.setEnabled(allowed && ready);
        // Mod eşitlendiğinde "izin yok" yalnız geçiş anında görülür: PC henüz yeni izinleri vermemiştir
        boolean waiting = switching || (pc != null && !allowed && SystemClock.elapsedRealtime() < settleUntil);
        if (switching) start.setEnabled(false);
        start.setText(waiting ? R.string.myg_switching_mode : deck ? R.string.myg_open_deck
                : running ? R.string.myg_resume_monitor
                : ready || !allowed ? R.string.myg_start_monitor : R.string.myg_preparing);
        findViewById(R.id.mygQuitButton).setVisibility(running && allowed ? View.VISIBLE : View.GONE);

        int note = 0;
        if (waiting) note = 0;
        else if (!allowed) note = deck ? R.string.myg_note_pc_in_monitor : R.string.myg_note_pc_not_monitor;
        else if (known && !deck && !running && !(c.vDisplaySupported && c.vDisplayDriverReady)) note = R.string.myg_note_driver;
        TextView noteView = findViewById(R.id.mygActionNote);
        noteView.setVisibility(note == 0 ? View.GONE : View.VISIBLE);
        if (note != 0) noteView.setText(note);
        autoOpen(start.isEnabled());
    }

    private void startMonitor() {
        ComputerDetails c = computer;
        if (c == null || managerBinder == null) return;
        if (c.runningGameId != 0) {
            ServerHelper.doStart(this, runningApp(c), c, managerBinder, true);
            return;
        }
        if (apps.isEmpty()) return;
        NvApp desktop = apps.get(0);
        for (NvApp a : apps) {
            if (!VIRTUAL_DISPLAY_APP.equals(a.getAppName())) { desktop = a; break; }
        }
        final NvApp target = desktop;
        if (c.vDisplaySupported && c.vDisplayDriverReady) {
            ServerHelper.doStart(this, target, c, managerBinder, true);
        } else {
            UiHelper.displayVdisplayConfirmationDialog(this, c,
                    () -> ServerHelper.doStart(this, target, c, managerBinder, true), null);
        }
    }

    private NvApp runningApp(ComputerDetails c) {
        for (NvApp a : apps) {
            if (a.getAppId() == c.runningGameId) return a;
        }
        return new NvApp(null, null, c.runningGameId, false);
    }

    private void quitSession() {
        ComputerDetails c = computer;
        if (c == null || managerBinder == null || c.runningGameId == 0) return;
        UiHelper.displayQuitConfirmationDialog(this, () -> {
            suspendUpdates = true;
            ServerHelper.doQuit(this, c, runningApp(c), managerBinder, () -> {
                suspendUpdates = false;
                if (poller != null) poller.pollNow();
            });
        }, null);
    }

    /** Deck paneli: motor (yayın) gerekmez; PC'deki Deck sunucusuna pinli sertifika + eşleştirme kimliğiyle bağlanır. */
    private void openDeck() {
        ComputerDetails c = computer;
        if (c == null || c.serverCert == null || c.activeAddress == null) {
            Toast.makeText(this, R.string.myg_deck_not_ready, Toast.LENGTH_LONG).show();
            return;
        }
        try {
            startActivity(com.limelight.deck.DeckActivity.intent(this, c.uuid, c.name, c.activeAddress.address, c.serverCert));
        } catch (Exception e) {
            Toast.makeText(this, R.string.myg_deck_not_ready, Toast.LENGTH_LONG).show();
        }
    }

    // ---------------- Yerleşim ve görüntü ayarları ----------------

    /** Geniş ekranda (720dp ve üstü) mod ve ayrıntı yan yana, dar ekranda alt alta. */
    private void applyBodyOrientation(Configuration config) {
        boolean wide = config.screenWidthDp >= WIDE_LAYOUT_DP;
        LinearLayout body = findViewById(R.id.mygAppBody);
        View modes = findViewById(R.id.mygModeColumn);
        View detail = findViewById(R.id.mygDetailColumn);
        // Geniş ekranda içerik ve ana buton okunur genişlikte ortalanır, çizimler büyür
        float d = getResources().getDisplayMetrics().density;
        int side = Math.round(Math.max(16, (config.screenWidthDp - 1080) / 2f) * d);
        body.setPadding(side, Math.round((wide ? 20 : 6) * d), side, Math.round(16 * d));
        View actions = findViewById(R.id.mygActionBar);
        actions.setPadding(side, actions.getPaddingTop(), side, actions.getPaddingBottom());
        for (int id : new int[] { R.id.mygModeMonitorImage, R.id.mygModeDeckImage }) {
            View image = findViewById(id);
            image.getLayoutParams().height = Math.round((wide ? 148 : 84) * d);
            image.requestLayout();
        }
        body.setOrientation(wide ? LinearLayout.HORIZONTAL : LinearLayout.VERTICAL);
        int gap = Math.round(16 * getResources().getDisplayMetrics().density);
        modes.setLayoutParams(columnParams(wide, 0, 0));
        // Geniş ekranda ayrıntı kartı, soldaki kartlarla aynı hizadan başlasın (başlık satırı kadar aşağıda)
        detail.setLayoutParams(columnParams(wide, wide ? gap : 0, wide ? Math.round(33 * getResources().getDisplayMetrics().density) : gap));
    }

    private static LinearLayout.LayoutParams columnParams(boolean wide, int start, int top) {
        LinearLayout.LayoutParams p = wide
                ? new LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f)
                : new LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT);
        p.setMarginStart(start);
        p.topMargin = top;
        return p;
    }

    /** Çipleri kaydedilmiş gerçek tercihlerle doldurur. Aktif profil varsa değerleri profil belirler; çipler kilitlenir. */
    private void bindDisplayOptions() {
        ChipGroup resGroup = findViewById(R.id.mygResGroup);
        if (resGroup == null) return;
        bindingDisplayOptions = true;
        prefConfig = PreferenceConfiguration.readPreferences(this);
        SharedPreferences effective = ProfilesManager.getInstance().getOverlayingSharedPreferences(this);
        String profileName = ProfilesManager.getInstance().getActiveName();
        boolean editable = profileName == null || profileName.isEmpty();

        TextView note = findViewById(R.id.mygProfileNote);
        note.setVisibility(editable ? View.GONE : View.VISIBLE);
        if (!editable) note.setText(getString(R.string.myg_display_profile_locked, profileName));

        // Çözünürlük: cihaz ekranından büyük seçenekler gösterilmez
        int[] screen = physicalScreenSize();
        int screenLong = Math.max(screen[0], screen[1]);
        String storedRes = effective.getString(PREF_RESOLUTION, PreferenceConfiguration.getDefaultResolution(this));
        String[] resNames = getResources().getStringArray(R.array.resolution_names);
        String[] resValues = getResources().getStringArray(R.array.resolution_values);
        resGroup.removeAllViews();
        // Bu cihazın kendi çözünürlüğü ilk seçenek: ek monitörde görüntü ekranı tam doldurur
        String nativeRes = PreferenceConfiguration.getDefaultResolution(this);
        boolean resMatched = nativeRes.equals(storedRes);
        addChoiceChip(resGroup, getString(R.string.myg_res_native), resMatched, editable, () -> saveResolution(nativeRes));
        for (int i = 0; i < resValues.length; i++) {
            int w = Integer.parseInt(resValues[i].split("x")[0]);
            boolean current = resValues[i].equals(storedRes);
            if ((w > screenLong || w < 1280 || resValues[i].equals(nativeRes)) && !(current && !resMatched)) continue;
            resMatched |= current;
            final String value = resValues[i];
            addChoiceChip(resGroup, resNames[i], current, editable, () -> saveResolution(value));
        }
        if (!resMatched) {
            // Yerel/özel çözünürlük: yalnızca gösterilir, Ayarlar ekranından değiştirilir
            String prefix = getString(PreferenceConfiguration.isNativeResolution(prefConfig.width, prefConfig.height)
                    ? R.string.resolution_prefix_native : R.string.resolution_prefix_custom);
            addChoiceChip(resGroup, prefix + " " + prefConfig.width + "×" + prefConfig.height, true, editable, null);
        }

        // Yenileme hızı: ekranın desteklediği en yüksek hızdan fazlası gösterilmez (FPS kilidi kapalıysa)
        float maxRefresh = maxDisplayRefreshRate();
        String storedFps = currentFpsString();
        String[] fpsNames = getResources().getStringArray(R.array.fps_names);
        String[] fpsValues = getResources().getStringArray(R.array.fps_values);
        ChipGroup fpsGroup = findViewById(R.id.mygFpsGroup);
        fpsGroup.removeAllViews();
        boolean fpsMatched = false;
        for (int i = 0; i < fpsValues.length; i++) {
            int f = Integer.parseInt(fpsValues[i]);
            boolean current = fpsValues[i].equals(storedFps);
            if (!prefConfig.unlockFps && f > maxRefresh + 2 && !current) continue;
            fpsMatched |= current;
            final String value = fpsValues[i];
            addChoiceChip(fpsGroup, fpsNames[i], current, editable, () -> {
                SharedPreferences.Editor e = androidx.preference.PreferenceManager.getDefaultSharedPreferences(this).edit();
                e.putString(PREF_FPS, value);
                e.putInt(PREF_BITRATE, PreferenceConfiguration.getDefaultBitrate(currentResString(), value));
                e.apply();
            });
        }
        if (!fpsMatched) addChoiceChip(fpsGroup, Math.round(prefConfig.fps) + " " + getString(R.string.fps_suffix_fps), true, editable, null);

        // Yön: otomatik döndür ya da mevcut yönde sabit (yayın ekranının mevcut davranışı)
        ChipGroup orientGroup = findViewById(R.id.mygOrientGroup);
        orientGroup.removeAllViews();
        boolean auto = prefConfig.autoOrientation;
        addChoiceChip(orientGroup, getString(R.string.myg_orient_auto), auto, editable,
                () -> putBoolean(PREF_AUTO_ORIENTATION, true));
        addChoiceChip(orientGroup, getString(R.string.myg_orient_locked), !auto, editable,
                () -> putBoolean(PREF_AUTO_ORIENTATION, false));

        bindingDisplayOptions = false;
    }

    private void saveResolution(String value) {
        androidx.preference.PreferenceManager.getDefaultSharedPreferences(this).edit()
                .putString(PREF_RESOLUTION, value)
                .putInt(PREF_BITRATE, PreferenceConfiguration.getDefaultBitrate(value, currentFpsString()))   // Ayarlar ekranıyla aynı
                .apply();
    }

    private String currentResString() {
        return ProfilesManager.getInstance().getOverlayingSharedPreferences(this)
                .getString(PREF_RESOLUTION, PreferenceConfiguration.getDefaultResolution(this));
    }

    private String currentFpsString() {
        return ProfilesManager.getInstance().getOverlayingSharedPreferences(this)
                .getString(PREF_FPS, "60");   // PreferenceConfiguration.DEFAULT_FPS
    }

    private void putBoolean(String key, boolean value) {
        androidx.preference.PreferenceManager.getDefaultSharedPreferences(this).edit().putBoolean(key, value).apply();
    }

    private void addChoiceChip(ChipGroup group, String text, boolean checked, boolean enabled, @Nullable Runnable onSelect) {
        Chip chip = new Chip(this);
        chip.setText(text);
        chip.setCheckable(true);
        chip.setCheckedIconVisible(false);
        chip.setChipBackgroundColorResource(R.color.myg_chip_bg);
        chip.setChipStrokeColorResource(R.color.myg_chip_stroke);
        chip.setChipStrokeWidth(getResources().getDisplayMetrics().density);
        chip.setTextColor(getResources().getColorStateList(R.color.myg_chip_text));
        chip.setEnsureMinTouchTargetSize(true);
        chip.setChecked(checked);
        chip.setEnabled(enabled && (onSelect != null || checked));
        chip.setOnCheckedChangeListener((b, isChecked) -> {
            if (bindingDisplayOptions || !isChecked || onSelect == null) return;
            onSelect.run();
            prefConfig = PreferenceConfiguration.readPreferences(this);
        });
        group.addView(chip);
    }

    private int[] physicalScreenSize() {
        DisplayMetrics m = new DisplayMetrics();
        getWindowManager().getDefaultDisplay().getRealMetrics(m);
        return new int[] { m.widthPixels, m.heightPixels };
    }

    private float maxDisplayRefreshRate() {
        Display display = getWindowManager().getDefaultDisplay();
        float max = display.getRefreshRate();
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.M) {
            for (Display.Mode mode : display.getSupportedModes()) max = Math.max(max, mode.getRefreshRate());
        }
        return max;
    }

    /** Başlığın altındaki satır: gerçek ağ arayüzünden USB / Wi-Fi tespiti ve PC adresi. */
    private void updateConnectionLine(@Nullable ComputerDetails c) {
        TextView title = findViewById(R.id.mygConnTitle);
        if (c == null || c.activeAddress == null) {
            title.setText(R.string.myg_conn_checking);
            return;
        }
        String ifName = localInterfaceFor(c.activeAddress.address);
        String n = ifName == null ? "" : ifName.toLowerCase(java.util.Locale.ROOT);
        boolean usb = n.startsWith("rndis") || n.startsWith("usb") || n.startsWith("ncm");
        boolean wifi = n.startsWith("wlan") || n.startsWith("wifi");
        boolean eth = n.startsWith("eth");
        int text = usb ? R.string.myg_conn_usb : wifi ? R.string.myg_conn_wifi : eth ? R.string.myg_conn_ethernet : R.string.myg_conn_network;
        title.setText(getString(text) + " · " + c.activeAddress.address);
        ((ImageView) findViewById(R.id.mygConnIcon)).setImageResource(usb ? R.drawable.ic_usb : wifi ? R.drawable.ic_wifi : R.drawable.ic_computer);
    }

    /** PC adresinin bulunduğu alt ağa sahip yerel ağ arayüzünün adı (rndis0, wlan0 …); bulunamazsa null. */
    @Nullable
    private static String localInterfaceFor(String host) {
        try {
            InetAddress target = InetAddress.getByName(host);   // adres IP ise ağ sorgusu yapılmaz
            if (!(target instanceof Inet4Address)) return null;
            byte[] t = target.getAddress();
            for (NetworkInterface ni : Collections.list(NetworkInterface.getNetworkInterfaces())) {
                if (!ni.isUp() || ni.isLoopback()) continue;
                for (InterfaceAddress ia : ni.getInterfaceAddresses()) {
                    if (!(ia.getAddress() instanceof Inet4Address)) continue;
                    byte[] a = ia.getAddress().getAddress();
                    int prefix = ia.getNetworkPrefixLength();
                    if (prefix <= 0 || prefix > 32) continue;
                    int mask = prefix == 32 ? -1 : ~((1 << (32 - prefix)) - 1);
                    int ai = ((a[0] & 0xff) << 24) | ((a[1] & 0xff) << 16) | ((a[2] & 0xff) << 8) | (a[3] & 0xff);
                    int ti = ((t[0] & 0xff) << 24) | ((t[1] & 0xff) << 16) | ((t[2] & 0xff) << 8) | (t[3] & 0xff);
                    if ((ai & mask) == (ti & mask)) return ni.getName();
                }
            }
        } catch (Exception ignored) {
            // Tespit edilemezse genel "ağ" gösterilir
        }
        return null;
    }
}
