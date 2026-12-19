package com.limelight;

import java.io.IOException;
import java.io.StringReader;
import java.util.HashSet;
import java.util.List;

import com.google.android.material.floatingactionbutton.ExtendedFloatingActionButton;
import com.limelight.computers.ComputerManagerListener;
import com.limelight.computers.ComputerManagerService;
import com.limelight.grid.AppGridAdapter;
import com.limelight.nvstream.http.ComputerDetails;
import com.limelight.nvstream.http.NvApp;
import com.limelight.nvstream.http.NvHTTP;
import com.limelight.nvstream.http.PairingManager;
import com.limelight.preferences.PreferenceConfiguration;
import com.limelight.preferences.StreamSettings;
import com.limelight.profiles.ProfilesManager;
import com.limelight.ui.AdapterFragment;
import com.limelight.ui.AdapterFragmentCallbacks;
import com.limelight.utils.CacheHelper;
import com.limelight.utils.Dialog;
import com.limelight.utils.ServerHelper;
import com.limelight.utils.ShortcutHelper;
import com.limelight.utils.SpinnerDialog;
import com.limelight.utils.UiHelper;

import android.app.Activity;
import android.app.Service;
import android.content.ComponentName;
import android.content.Intent;
import android.content.ServiceConnection;
import android.content.SharedPreferences;
import android.content.res.Configuration;
import android.graphics.Bitmap;
import android.graphics.drawable.BitmapDrawable;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.IBinder;
import android.view.ContextMenu;
import android.view.Menu;
import android.view.MenuItem;
import android.view.View;
import android.view.ContextMenu.ContextMenuInfo;
import android.widget.AbsListView;
import android.widget.AdapterView;
import android.widget.AdapterView.OnItemClickListener;
import android.widget.ImageView;
import android.widget.TextView;
import android.widget.Toast;
import android.widget.LinearLayout;
import android.util.DisplayMetrics;
import android.view.Display;

import com.google.android.material.button.MaterialButton;
import com.google.android.material.chip.Chip;
import com.google.android.material.chip.ChipGroup;
import com.google.android.material.switchmaterial.SwitchMaterial;

import java.net.Inet4Address;
import java.net.InetAddress;
import java.net.InterfaceAddress;
import java.net.NetworkInterface;
import java.util.Collections;
import android.widget.AdapterView.AdapterContextMenuInfo;

import androidx.annotation.Nullable;
import androidx.appcompat.app.AppCompatActivity;

import org.xmlpull.v1.XmlPullParserException;

public class AppView extends AppCompatActivity implements AdapterFragmentCallbacks {
    private AppGridAdapter appGridAdapter;
    private String uuidString;
    private ShortcutHelper shortcutHelper;

    private ComputerDetails computer;
    private ComputerManagerService.ApplistPoller poller;
    private SpinnerDialog blockingLoadSpinner;
    private String lastRawApplist;
    private int lastRunningAppId;
    private boolean suspendGridUpdates;
    private boolean inForeground;
    private boolean showHiddenApps;
    private HashSet<Integer> hiddenAppIds = new HashSet<>();

    private PreferenceConfiguration prefConfig;

    private final static int START_OR_RESUME_ID = 1;
    private final static int QUIT_ID = 2;
    private final static int START_WITH_QUIT = 4;
    private final static int VIEW_DETAILS_ID = 5;
    private final static int CREATE_SHORTCUT_ID = 6;
    private final static int EXPORT_LAUNCHER_FILE_ID = 7;
    private final static int HIDE_APP_ID = 8;
    private final static int START_WITH_VDISPLAY = 20;
    private final static int START_WITH_QUIT_VDISPLAY = 21;

    public final static String HIDDEN_APPS_PREF_FILENAME = "HiddenApps";

    public final static String NAME_EXTRA = "Name";
    public final static String UUID_EXTRA = "UUID";
    public final static String NEW_PAIR_EXTRA = "NewPair";
    public final static String SHOW_HIDDEN_APPS_EXTRA = "ShowHiddenApps";

    private ComputerManagerService.ComputerManagerBinder managerBinder;
    private final ServiceConnection serviceConnection = new ServiceConnection() {
        public void onServiceConnected(ComponentName className, IBinder binder) {
            final ComputerManagerService.ComputerManagerBinder localBinder =
                    ((ComputerManagerService.ComputerManagerBinder)binder);

            // Wait in a separate thread to avoid stalling the UI
            new Thread() {
                @Override
                public void run() {
                    // Wait for the binder to be ready
                    localBinder.waitForReady();

                    // Get the computer object
                    computer = localBinder.getComputer(uuidString);
                    if (computer == null) {
                        finish();
                        return;
                    }

                    // Add a launcher shortcut for this PC (forced, since this is user interaction)
                    shortcutHelper.createAppViewShortcut(computer, true, getIntent().getBooleanExtra(NEW_PAIR_EXTRA, false));
                    shortcutHelper.reportComputerShortcutUsed(computer);

                    try {
                        appGridAdapter = new AppGridAdapter(AppView.this,
                                PreferenceConfiguration.readPreferences(AppView.this),
                                computer, localBinder.getUniqueId(),
                                showHiddenApps);
                    } catch (Exception e) {
                        e.printStackTrace();
                        finish();
                        return;
                    }

                    appGridAdapter.updateHiddenApps(hiddenAppIds, true);

                    // Now make the binder visible. We must do this after appGridAdapter
                    // is set to prevent us from reaching updateUiWithServerinfo() and
                    // touching the appGridAdapter prior to initialization.
                    managerBinder = localBinder;

                    // Load the app grid with cached data (if possible).
                    // This must be done _before_ startComputerUpdates()
                    // so the initial serverinfo response can update the running
                    // icon.
                    populateAppGridWithCache();

                    // Start updates
                    startComputerUpdates();

                    runOnUiThread(new Runnable() {
                        @Override
                        public void run() {
                            if (isFinishing() || isChangingConfigurations()) {
                                return;
                            }

                            // Despite my best efforts to catch all conditions that could
                            // cause the activity to be destroyed when we try to commit
                            // I haven't been able to, so we have this try-catch block.
                            try {
                                getFragmentManager().beginTransaction()
                                        .replace(R.id.appFragmentContainer, new AdapterFragment())
                                        .commitAllowingStateLoss();
                            } catch (IllegalStateException e) {
                                e.printStackTrace();
                            }
                        }
                    });
                }
            }.start();
        }

        public void onServiceDisconnected(ComponentName className) {
            managerBinder = null;
        }
    };

    @Override
    public void onConfigurationChanged(Configuration newConfig) {
        super.onConfigurationChanged(newConfig);

        this.prefConfig = PreferenceConfiguration.readPreferences(this);
        applyMygBodyOrientation(newConfig);

        // If appGridAdapter is initialized, let it know about the configuration change.
        // If not, it will pick it up when it initializes.
        if (appGridAdapter != null) {
            // Update the app grid adapter to create grid items with the correct layout
            appGridAdapter.updateLayoutWithPreferences(this, this.prefConfig);

            try {
                // Reinflate the app grid itself to pick up the layout change
                getFragmentManager().beginTransaction()
                        .replace(R.id.appFragmentContainer, new AdapterFragment())
                        .commitAllowingStateLoss();
            } catch (IllegalStateException e) {
                e.printStackTrace();
            }
        }
    }

    private void startComputerUpdates() {
        // Don't start polling if we're not bound or in the foreground
        if (managerBinder == null || !inForeground) {
            return;
        }

        managerBinder.startPolling(new ComputerManagerListener() {
            @Override
            public void notifyComputerUpdated(final ComputerDetails details) {
                // Do nothing if updates are suspended
                if (suspendGridUpdates) {
                    return;
                }

                // Don't care about other computers
                if (!details.uuid.equalsIgnoreCase(uuidString)) {
                    return;
                }

                if (details.state == ComputerDetails.State.OFFLINE) {
                    // The PC is unreachable now
                    AppView.this.runOnUiThread(new Runnable() {
                        @Override
                        public void run() {
                            // Display a toast to the user and quit the activity
                            Toast.makeText(AppView.this, R.string.lost_connection, Toast.LENGTH_SHORT).show();
                            finish();
                        }
                    });

                    return;
                }

                // Close immediately if the PC is no longer paired
                if (details.state == ComputerDetails.State.ONLINE && details.pairState != PairingManager.PairState.PAIRED) {
                    AppView.this.runOnUiThread(new Runnable() {
                        @Override
                        public void run() {
                            // Disable shortcuts referencing this PC for now
                            shortcutHelper.disableComputerShortcut(details,
                                    getResources().getString(R.string.scut_not_paired));

                            // Display a toast to the user and quit the activity
                            Toast.makeText(AppView.this, R.string.scut_not_paired, Toast.LENGTH_SHORT).show();
                            finish();
                        }
                    });

                    return;
                }

                AppView.this.runOnUiThread(AppView.this::updateMygConnectionCard);

                // App list is the same or empty
                if (details.rawAppList == null || details.rawAppList.equals(lastRawApplist)) {

                    // Let's check if the running app ID changed
                    if (details.runningGameId != lastRunningAppId) {
                        // Update the currently running game using the app ID
                        lastRunningAppId = details.runningGameId;
                        updateUiWithServerinfo(details);
                    }

                    return;
                }

                lastRunningAppId = details.runningGameId;
                lastRawApplist = details.rawAppList;

                try {
                    updateUiWithAppList(NvHTTP.getAppListByReader(new StringReader(details.rawAppList)));
                    updateUiWithServerinfo(details);

                    if (blockingLoadSpinner != null) {
                        blockingLoadSpinner.dismiss();
                        blockingLoadSpinner = null;
                    }
                } catch (XmlPullParserException | IOException e) {
                    e.printStackTrace();
                }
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

        if (appGridAdapter != null) {
            appGridAdapter.cancelQueuedOperations();
        }
    }

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);

        // Assume we're in the foreground when created to avoid a race
        // between binding to CMS and onResume()
        inForeground = true;

        shortcutHelper = new ShortcutHelper(this);

        UiHelper.setLocale(this);

        setContentView(R.layout.activity_app_view);

        // Allow floating expanded PiP overlays while browsing apps
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            setShouldDockBigOverlays(false);
        }

        UiHelper.notifyNewRootView(this);

        // Setup the profiles button
        findViewById(R.id.profilesButton)
            .setOnClickListener(v -> startActivity(new Intent(this, ProfilesActivity.class)));

        showHiddenApps = getIntent().getBooleanExtra(SHOW_HIDDEN_APPS_EXTRA, false);
        uuidString = getIntent().getStringExtra(UUID_EXTRA);

        SharedPreferences hiddenAppsPrefs = getSharedPreferences(HIDDEN_APPS_PREF_FILENAME, MODE_PRIVATE);
        for (String hiddenAppIdStr : hiddenAppsPrefs.getStringSet(uuidString, new HashSet<String>())) {
            hiddenAppIds.add(Integer.parseInt(hiddenAppIdStr));
        }

        String computerName = getIntent().getStringExtra(NAME_EXTRA);

        TextView label = findViewById(R.id.appListText);
        setTitle(computerName);
        label.setText(computerName);

        this.prefConfig = PreferenceConfiguration.readPreferences(this);

        setupMygPanel();

        // Bind to the computer manager service
        bindService(new Intent(this, ComputerManagerService.class), serviceConnection,
                Service.BIND_AUTO_CREATE);
    }

    private void updateHiddenApps(boolean hideImmediately) {
        HashSet<String> hiddenAppIdStringSet = new HashSet<>();

        for (Integer hiddenAppId : hiddenAppIds) {
            hiddenAppIdStringSet.add(hiddenAppId.toString());
        }

        getSharedPreferences(HIDDEN_APPS_PREF_FILENAME, MODE_PRIVATE)
                .edit()
                .putStringSet(uuidString, hiddenAppIdStringSet)
                .apply();

        appGridAdapter.updateHiddenApps(hiddenAppIds, hideImmediately);
    }

    private void populateAppGridWithCache() {
        try {
            // Try to load from cache
            lastRawApplist = CacheHelper.readInputStreamToString(CacheHelper.openCacheFileForInput(getCacheDir(), "applist", uuidString));
            List<NvApp> applist = NvHTTP.getAppListByReader(new StringReader(lastRawApplist));
            updateUiWithAppList(applist);
            LimeLog.info("Loaded applist from cache");
        } catch (IOException | XmlPullParserException e) {
            if (lastRawApplist != null) {
                LimeLog.warning("Saved applist corrupted: "+lastRawApplist);
                e.printStackTrace();
            }
            LimeLog.info("Loading applist from the network");
            // We'll need to load from the network
            loadAppsBlocking();
        }
    }

    private void loadAppsBlocking() {
        blockingLoadSpinner = SpinnerDialog.displayDialog(this, getResources().getString(R.string.applist_refresh_title),
                getResources().getString(R.string.applist_refresh_msg), true);
    }

    @Override
    protected void onDestroy() {
        super.onDestroy();

        SpinnerDialog.closeDialogs(this);
        Dialog.closeDialogs();

        if (managerBinder != null) {
            unbindService(serviceConnection);
        }
    }

    @Override
    protected void onResume() {
        super.onResume();

        // Display a decoder crash notification if we've returned after a crash
        UiHelper.showDecoderCrashDialog(this);

        inForeground = true;
        startComputerUpdates();
        bindDisplayOptions();
        updateMygConnectionCard();

        ExtendedFloatingActionButton profilesButton = findViewById(R.id.profilesButton);
        // User report Samsung and Xiaomi devices have this problem
        // Why just these two brands have the most problems?
        if (profilesButton == null) {
            return;
        }
        String activeProfileName = ProfilesManager.getInstance().getActiveName();
        if (activeProfileName.isEmpty()) {
            profilesButton.shrink();
        } else {
            profilesButton.setText(activeProfileName);
            profilesButton.extend();
        }
    }

    @Override
    protected void onPause() {
        super.onPause();

        inForeground = false;
        stopComputerUpdates();
    }

    @Override
    protected void onActivityResult(int requestCode, int resultCode, @Nullable Intent data) {
        super.onActivityResult(requestCode, resultCode, data);

        if (requestCode == ShortcutHelper.REQUEST_CODE_EXPORT_ART_FILE) {
            if (resultCode == Activity.RESULT_OK && data != null && data.getData() != null) {
                Uri uri = data.getData();
                ShortcutHelper.writeArtFileToUri(this, uri);
            } else {
                // Clear the content if the user cancelled or if there was an error before this point
                ShortcutHelper.artFileContentToExport = null;
                // Show "File export cancelled." toast only if the user explicitly cancelled.
                if (resultCode == Activity.RESULT_CANCELED) {
                    Toast.makeText(this, R.string.file_export_cancelled, Toast.LENGTH_SHORT).show();
                }
            }
        }
    }

    @Override
    public void onCreateContextMenu(ContextMenu menu, View v, ContextMenuInfo menuInfo) {
        super.onCreateContextMenu(menu, v, menuInfo);

        AdapterContextMenuInfo info = (AdapterContextMenuInfo) menuInfo;
        AppObject selectedApp = (AppObject) appGridAdapter.getItem(info.position);

        menu.setHeaderTitle(selectedApp.app.getAppName());

        if (lastRunningAppId == 0) {
            if (prefConfig.useVirtualDisplay) {
                menu.add(Menu.NONE, START_OR_RESUME_ID, 1, getResources().getString(R.string.applist_menu_start_primarydisplay));
            } else {
                menu.add(Menu.NONE, START_WITH_VDISPLAY, 1, getResources().getString(R.string.applist_menu_start_vdisplay));
            }
        } else {
            if (lastRunningAppId == selectedApp.app.getAppId()) {
                menu.add(Menu.NONE, START_OR_RESUME_ID, 1, getResources().getString(R.string.applist_menu_resume));
                menu.add(Menu.NONE, QUIT_ID, 2, getResources().getString(R.string.applist_menu_quit));
            }
            else {
                if (prefConfig.useVirtualDisplay) {
                    menu.add(Menu.NONE, START_WITH_QUIT_VDISPLAY, 1, getResources().getString(R.string.applist_menu_quit_and_start));
                    menu.add(Menu.NONE, START_WITH_QUIT, 2, getResources().getString(R.string.applist_menu_quit_and_start_primarydisplay));
                } else{
                    menu.add(Menu.NONE, START_WITH_QUIT, 1, getResources().getString(R.string.applist_menu_quit_and_start));
                    menu.add(Menu.NONE, START_WITH_QUIT_VDISPLAY, 2, getResources().getString(R.string.applist_menu_quit_and_start_vdisplay));
                }
            }
        }

        // Only show the hide checkbox if this is not the currently running app or it's already hidden
        if (lastRunningAppId != selectedApp.app.getAppId() || selectedApp.isHidden) {
            MenuItem hideAppItem = menu.add(Menu.NONE, HIDE_APP_ID, 3, getResources().getString(R.string.applist_menu_hide_app));
            hideAppItem.setCheckable(true);
            hideAppItem.setChecked(selectedApp.isHidden);
        }

        menu.add(Menu.NONE, VIEW_DETAILS_ID, 4, getResources().getString(R.string.applist_menu_details));

        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O) {
            // Only add an option to create shortcut if box art is loaded
            // and when we're in grid-mode (not list-mode).
            ImageView appImageView = info.targetView.findViewById(R.id.grid_image);
            if (appImageView != null) {
                // We have a grid ImageView, so we must be in grid-mode
                BitmapDrawable drawable = (BitmapDrawable)appImageView.getDrawable();
                if (drawable != null && drawable.getBitmap() != null) {
                    // We have a bitmap loaded too
                    menu.add(Menu.NONE, CREATE_SHORTCUT_ID, 5, getResources().getString(R.string.applist_menu_scut));
                }
            }
        }

        menu.add(Menu.NONE, EXPORT_LAUNCHER_FILE_ID, 6, getResources().getString(R.string.applist_menu_export_launcher));
    }

    @Override
    public void onContextMenuClosed(Menu menu) {
    }

    @Override
    public boolean onContextItemSelected(MenuItem item) {
        AdapterContextMenuInfo info = (AdapterContextMenuInfo) item.getMenuInfo();
        final AppObject app = (AppObject) appGridAdapter.getItem(info.position);
        int itemId = item.getItemId();
        switch (itemId) {
            case START_WITH_QUIT:
            case START_WITH_QUIT_VDISPLAY: {
                boolean withVDiaplay = itemId == START_WITH_QUIT_VDISPLAY;
                if (withVDiaplay && !(computer.vDisplaySupported && computer.vDisplayDriverReady)) {
                    UiHelper.displayVdisplayConfirmationDialog(
                        AppView.this,
                        computer,
                        () -> UiHelper.displayQuitConfirmationDialog(this, new Runnable() {
                            @Override
                            public void run() {
                                ServerHelper.doStart(AppView.this, app.app, computer, managerBinder, true);
                            }
                        }, null),
                        null
                    );
                } else {
                    // Display a confirmation dialog first
                    UiHelper.displayQuitConfirmationDialog(this, new Runnable() {
                        @Override
                        public void run() {
                            ServerHelper.doStart(AppView.this, app.app, computer, managerBinder, withVDiaplay);
                        }
                    }, null);
                }
                return true;
            }

            case START_OR_RESUME_ID:
            case START_WITH_VDISPLAY: {
                boolean withVDiaplay = itemId == START_WITH_VDISPLAY;
                if (withVDiaplay && !(computer.vDisplaySupported && computer.vDisplayDriverReady)) {
                    UiHelper.displayVdisplayConfirmationDialog(
                            AppView.this,
                            computer,
                            () -> ServerHelper.doStart(AppView.this, app.app, computer, managerBinder, true),
                            null
                    );
                } else {
                    // Resume is the same as start for us
                    ServerHelper.doStart(AppView.this, app.app, computer, managerBinder, withVDiaplay);
                }
                return true;
            }

            case QUIT_ID: {
                // Display a confirmation dialog first
                UiHelper.displayQuitConfirmationDialog(this, new Runnable() {
                    @Override
                    public void run() {
                        suspendGridUpdates = true;
                        ServerHelper.doQuit(AppView.this, computer,
                                app.app, managerBinder, new Runnable() {
                                    @Override
                                    public void run() {
                                        // Trigger a poll immediately
                                        suspendGridUpdates = false;
                                        if (poller != null) {
                                            poller.pollNow();
                                        }
                                    }
                                });
                    }
                }, null);
                return true;
            }

            case VIEW_DETAILS_ID: {
                Dialog.displayDialog(AppView.this, getResources().getString(R.string.title_details), app.app.toString(), false);
                return true;
            }

            case HIDE_APP_ID: {
                if (item.isChecked()) {
                    // Transitioning hidden to shown
                    hiddenAppIds.remove(app.app.getAppId());
                } else {
                    // Transitioning shown to hidden
                    hiddenAppIds.add(app.app.getAppId());
                }
                updateHiddenApps(false);
                return true;
            }

            case CREATE_SHORTCUT_ID: {
                ImageView appImageView = info.targetView.findViewById(R.id.grid_image);
                Bitmap appBits = ((BitmapDrawable) appImageView.getDrawable()).getBitmap();
                if (!shortcutHelper.createPinnedGameShortcut(computer, app.app, appBits)) {
                    Toast.makeText(AppView.this, getResources().getString(R.string.unable_to_pin_shortcut), Toast.LENGTH_LONG).show();
                }
                return true;
            }

            case EXPORT_LAUNCHER_FILE_ID: {
                if (app.app.getAppUUID() == null || (app.app.getAppUUID() != null && app.app.getAppUUID().isEmpty())) {
                    UiHelper.displayConfirmationDialog(
                            AppView.this,
                            getResources().getString(R.string.title_export_sunshine_launcher_file),
                            getResources().getString(R.string.message_export_sunshine_launcher_file),
                            getResources().getString(R.string.proceed),
                            getResources().getString(R.string.cancel),
                            () -> shortcutHelper.exportLauncherFile(computer, app.app),
                            null
                    );
                } else {
                    shortcutHelper.exportLauncherFile(computer, app.app);
                }
                return true;
            }

            default: {
                return super.onContextItemSelected(item);
            }
        }
    }

    private void updateUiWithServerinfo(final ComputerDetails details) {
        AppView.this.runOnUiThread(new Runnable() {
            @Override
            public void run() {
                boolean updated = false;

                    // Look through our current app list to tag the running app
                for (int i = 0; i < appGridAdapter.getCount(); i++) {
                    AppObject existingApp = (AppObject) appGridAdapter.getItem(i);

                    // There can only be one or zero apps running.
                    if (existingApp.isRunning &&
                            existingApp.app.getAppId() == details.runningGameId) {
                        // This app was running and still is, so we're done now
                        return;
                    }
                    else if (existingApp.app.getAppId() == details.runningGameId) {
                        // This app wasn't running but now is
                        existingApp.isRunning = true;
                        updated = true;
                    }
                    else if (existingApp.isRunning) {
                        // This app was running but now isn't
                        existingApp.isRunning = false;
                        updated = true;
                    }
                    else {
                        // This app wasn't running and still isn't
                    }
                }

                if (updated) {
                    appGridAdapter.notifyDataSetChanged();
                }
            }
        });
    }

    private void updateUiWithAppList(final List<NvApp> appList) {
        AppView.this.runOnUiThread(new Runnable() {
            @Override
            public void run() {
                boolean updated = false;

                // First handle app updates and additions
                for (NvApp app : appList) {
                    boolean foundExistingApp = false;

                    // Try to update an existing app in the list first
                    for (int i = 0; i < appGridAdapter.getCount(); i++) {
                        AppObject existingApp = (AppObject) appGridAdapter.getItem(i);
                        if (existingApp.app.getAppId() == app.getAppId()) {
                            // Found the app; update its properties
                            if (!existingApp.app.getAppName().equals(app.getAppName())) {
                                existingApp.app.setAppName(app.getAppName());
                                updated = true;
                            }

                            foundExistingApp = true;
                            break;
                        }
                    }

                    if (!foundExistingApp) {
                        // This app must be new
                        appGridAdapter.addApp(new AppObject(app));

                        // We could have a leftover shortcut from last time this PC was paired
                        // or if this app was removed then added again. Enable those shortcuts
                        // again if present.
                        shortcutHelper.enableAppShortcut(computer, app);

                        updated = true;
                    }
                }

                // Next handle app removals
                int i = 0;
                while (i < appGridAdapter.getCount()) {
                    boolean foundExistingApp = false;
                    AppObject existingApp = (AppObject) appGridAdapter.getItem(i);

                    // Check if this app is in the latest list
                    for (NvApp app : appList) {
                        if (existingApp.app.getAppId() == app.getAppId()) {
                            foundExistingApp = true;
                            break;
                        }
                    }

                    // This app was removed in the latest app list
                    if (!foundExistingApp) {
                        shortcutHelper.disableAppShortcut(computer, existingApp.app, getString(R.string.app_removed_from_pc));
                        appGridAdapter.removeApp(existingApp);
                        updated = true;

                        // Check this same index again because the item at i+1 is now at i after
                        // the removal
                        continue;
                    }

                    // Move on to the next item
                    i++;
                }

                if (updated) {
                    appGridAdapter.notifyDataSetChanged();
                }
            }
        });
    }

    @Override
    public int getAdapterFragmentLayoutId() {
        return PreferenceConfiguration.readPreferences(AppView.this).smallIconMode ?
                    R.layout.app_grid_view_small : R.layout.app_grid_view;
    }

    @Override
    public void receiveAbsListView(AbsListView listView) {
        listView.setAdapter(appGridAdapter);
        listView.setOnItemClickListener(new OnItemClickListener() {
            @Override
            public void onItemClick(AdapterView<?> arg0, View arg1, int pos,
                                    long id) {
                AppObject app = (AppObject) appGridAdapter.getItem(pos);

                // Only open the context menu if something is running, otherwise start it
                if (lastRunningAppId != 0) {
                    if (prefConfig.resumeWithoutConfirm && lastRunningAppId == app.app.getAppId()) {
                        ServerHelper.doStart(AppView.this, app.app, computer, managerBinder, prefConfig.useVirtualDisplay);
                    } else {
                        openContextMenu(arg1);
                    }
                } else {
                    startAppWithVdisplayCheck(app);
                }
            }
        });
        UiHelper.applyStatusBarPadding(listView);
        registerForContextMenu(listView);
        listView.requestFocus();
    }

    /** Kart dokunuşuyla aynı başlatma yolu: sanal ekran sürücüsü hazır değilse önce onay. */
    private void startAppWithVdisplayCheck(AppObject app) {
        if (prefConfig.useVirtualDisplay && !(computer.vDisplaySupported && computer.vDisplayDriverReady)) {
            UiHelper.displayVdisplayConfirmationDialog(
                    AppView.this,
                    computer,
                    () -> ServerHelper.doStart(AppView.this, app.app, computer, managerBinder, true),
                    null
            );
        } else {
            ServerHelper.doStart(AppView.this, app.app, computer, managerBinder, prefConfig.useVirtualDisplay);
        }
    }

    // ---------------- MYG ekran paneli (yalnızca UI; başlatma mantığı yukarıdaki yollarla aynı) ----------------

    // PreferenceConfiguration / StreamSettings ile aynı anahtarlar
    private static final String PREF_RESOLUTION = "list_resolution";
    private static final String PREF_FPS = "list_fps";
    private static final String PREF_BITRATE = "seekbar_bitrate_kbps";
    private static final String PREF_AUTO_ORIENTATION = "checkbox_auto_orientation";
    private static final String PREF_VIRTUAL_DISPLAY = "checkbox_use_virtual_display";

    private boolean bindingDisplayOptions;

    private void setupMygPanel() {
        findViewById(R.id.mygStartButton).setOnClickListener(v -> startPrimaryApp());
        findViewById(R.id.mygAllSettings).setOnClickListener(v -> startActivity(new Intent(this, StreamSettings.class)));
        findViewById(R.id.mygDisplaySummaryRow).setOnClickListener(v -> setDisplayOptionsExpanded(
                findViewById(R.id.mygDisplayOptions).getVisibility() != View.VISIBLE));
        applyMygBodyOrientation(getResources().getConfiguration());
        bindDisplayOptions();
        updateMygConnectionCard();
    }

    /** Geniş ekranda (>= 720dp) iki kolon ve açık ayarlar; dar ekranda dikey ve katlanmış ayarlar. */
    private void applyMygBodyOrientation(Configuration config) {
        LinearLayout body = findViewById(R.id.mygAppBody);
        View panel = findViewById(R.id.mygAppPanelScroll);
        View apps = findViewById(R.id.mygAppsColumn);
        if (body == null) return;
        boolean wide = config.screenWidthDp >= 720;
        float density = getResources().getDisplayMetrics().density;
        body.setOrientation(wide ? LinearLayout.HORIZONTAL : LinearLayout.VERTICAL);
        panel.setLayoutParams(wide
                ? new LinearLayout.LayoutParams((int) (380 * density), LinearLayout.LayoutParams.MATCH_PARENT)
                : new LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, LinearLayout.LayoutParams.WRAP_CONTENT));
        apps.setLayoutParams(wide
                ? new LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.MATCH_PARENT, 1f)
                : new LinearLayout.LayoutParams(LinearLayout.LayoutParams.MATCH_PARENT, 0, 1f));
        setDisplayOptionsExpanded(wide);
    }

    private void setDisplayOptionsExpanded(boolean expanded) {
        View options = findViewById(R.id.mygDisplayOptions);
        if (options == null) return;
        options.setVisibility(expanded ? View.VISIBLE : View.GONE);
        findViewById(R.id.mygDisplayExpand).setRotation(expanded ? 180f : 0f);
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
        boolean resMatched = false;
        for (int i = 0; i < resValues.length; i++) {
            int w = Integer.parseInt(resValues[i].split("x")[0]);
            boolean current = resValues[i].equals(storedRes);
            if (w > screenLong && !current) continue;
            resMatched |= current;
            final String value = resValues[i];
            addChoiceChip(resGroup, resNames[i], current, editable, () -> {
                SharedPreferences.Editor e = androidx.preference.PreferenceManager.getDefaultSharedPreferences(this).edit();
                e.putString(PREF_RESOLUTION, value);
                e.putInt(PREF_BITRATE, PreferenceConfiguration.getDefaultBitrate(value, currentFpsString()));   // Ayarlar ekranıyla aynı
                e.apply();
            });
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

        SwitchMaterial vd = findViewById(R.id.mygVdSwitch);
        vd.setOnCheckedChangeListener(null);
        vd.setChecked(prefConfig.useVirtualDisplay);
        vd.setEnabled(editable);
        vd.setOnCheckedChangeListener((b, checked) -> {
            if (bindingDisplayOptions) return;
            putBoolean(PREF_VIRTUAL_DISPLAY, checked);
            refreshDisplaySummary();
        });

        refreshDisplaySummary();
        bindingDisplayOptions = false;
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
            refreshDisplaySummary();
        });
        group.addView(chip);
    }

    private void refreshDisplaySummary() {
        TextView summary = findViewById(R.id.mygDisplaySummary);
        if (summary == null) return;
        prefConfig = PreferenceConfiguration.readPreferences(this);
        summary.setText(prefConfig.width + "×" + prefConfig.height + " · " + Math.round(prefConfig.fps) + " "
                + getString(R.string.fps_suffix_fps) + " · "
                + getString(prefConfig.autoOrientation ? R.string.myg_orient_auto_short : R.string.myg_orient_locked_short)
                + (prefConfig.useVirtualDisplay ? " · " + getString(R.string.myg_display_vd) : ""));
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

    /** Ana buton: çalışan ekran varsa ona dön, yoksa ilk ekranı kart dokunuşuyla aynı yoldan başlat. */
    private void startPrimaryApp() {
        if (computer == null || managerBinder == null || appGridAdapter == null || appGridAdapter.getCount() == 0) {
            Toast.makeText(this, R.string.myg_no_screen, Toast.LENGTH_SHORT).show();
            return;
        }
        AppObject target = null;
        for (int i = 0; i < appGridAdapter.getCount(); i++) {
            AppObject a = (AppObject) appGridAdapter.getItem(i);
            if (a.isRunning) { target = a; break; }
        }
        if (target != null) {
            ServerHelper.doStart(AppView.this, target.app, computer, managerBinder, prefConfig.useVirtualDisplay);   // devam et
        } else {
            startAppWithVdisplayCheck((AppObject) appGridAdapter.getItem(0));
        }
    }

    /** Bağlantı kartı: gerçek ağ arayüzünden USB / Wi-Fi tespiti ve PC durumu. */
    private void updateMygConnectionCard() {
        TextView title = findViewById(R.id.mygConnTitle);
        if (title == null) return;
        TextView detail = findViewById(R.id.mygConnDetail);
        TextView badge = findViewById(R.id.mygConnBadge);
        ImageView icon = findViewById(R.id.mygConnIcon);
        ImageView dot = findViewById(R.id.mygConnDot);
        MaterialButton start = findViewById(R.id.mygStartButton);

        ComputerDetails c = computer;
        if (c == null || c.activeAddress == null) {
            title.setText(R.string.myg_conn_checking);
            detail.setText("");
            badge.setText("");
            dot.setImageResource(R.drawable.myg_status_dot_neutral);
            return;
        }

        String ifName = localInterfaceFor(c.activeAddress.address);
        String n = ifName == null ? "" : ifName.toLowerCase(java.util.Locale.ROOT);
        boolean usb = n.startsWith("rndis") || n.startsWith("usb") || n.startsWith("ncm");
        boolean wifi = n.startsWith("wlan") || n.startsWith("wifi");
        boolean eth = n.startsWith("eth");
        title.setText(usb ? R.string.myg_conn_usb : wifi ? R.string.myg_conn_wifi : eth ? R.string.myg_conn_ethernet : R.string.myg_conn_network);
        icon.setImageResource(usb ? R.drawable.ic_usb : wifi ? R.drawable.ic_wifi : R.drawable.ic_computer);

        boolean running = c.runningGameId != 0;
        boolean vdMissing = prefConfig.useVirtualDisplay && !(c.vDisplaySupported && c.vDisplayDriverReady);
        detail.setText(vdMissing ? c.activeAddress.address + " · " + getString(R.string.myg_conn_vd_missing) : c.activeAddress.address);
        if (running) {
            badge.setText(R.string.myg_conn_badge_active);
            badge.setTextColor(getResources().getColor(R.color.myg_green));
            dot.setImageResource(R.drawable.myg_status_dot);
        } else if (vdMissing) {
            badge.setText(R.string.myg_conn_badge_vd_missing);
            badge.setTextColor(getResources().getColor(R.color.myg_orange));
            dot.setImageResource(R.drawable.myg_status_dot_neutral);
        } else {
            badge.setText(R.string.myg_conn_badge_ready);
            badge.setTextColor(getResources().getColor(R.color.myg_blue));
            dot.setImageResource(R.drawable.myg_status_dot_neutral);
        }
        start.setText(running ? R.string.myg_resume_monitor : R.string.myg_start_monitor);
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

    public static class AppObject {
        public final NvApp app;
        public boolean isRunning;
        public boolean isHidden;

        public AppObject(NvApp app) {
            if (app == null) {
                throw new IllegalArgumentException("app must not be null");
            }
            this.app = app;
        }

        @Override
        public String toString() {
            return app.getAppName();
        }
    }
}
