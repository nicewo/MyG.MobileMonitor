package com.limelight;

import android.app.AlertDialog;
import android.content.Context;
import android.os.Handler;
import android.os.Looper;
import android.os.SystemClock;
import android.view.View;
import android.view.ViewGroup;
import android.widget.FrameLayout;
import android.widget.Toast;

import com.limelight.binding.audio.AndroidAudioRenderer;
import com.limelight.binding.input.KeyboardTranslator;
import com.limelight.deck.ModeLink;
import com.limelight.deck.SessionRequest;
import com.limelight.deck.SessionState;
import com.limelight.ui.EdgeHandleView;
import com.limelight.ui.QuickStripItems;
import com.limelight.ui.QuickStripItems.Item;
import com.limelight.ui.QuickStripView;
import com.limelight.ui.QuickStripView.Button;
import com.limelight.ui.QuickStripView.Entry;

import java.util.ArrayList;
import java.util.List;

/**
 * Yayın ekranının kenar tutamağı ve kısayol şeridi. Ekran ve ses seçimi yalnız PC'nin bildirdiği durumdan gösterilir. "PC" ses
 * modunda yalnız uygulamanın kendi çıkışı kısılır; sistem ses düzeyine hiç dokunulmaz.
 */
final class GameQuickStrip implements ModeLink.SessionListener, QuickStripView.Listener {
    private static final String COPY = "copy", PASTE = "paste", VOLUME = "volume";

    private final Game game;
    private final AndroidAudioRenderer audio;
    private final EdgeHandleView handle;
    private final QuickStripView strip;
    private final Handler handler = new Handler(Looper.getMainLooper());
    private final SessionRequest request = new SessionRequest();
    private final Runnable timeout = this::onTimeout;
    private SessionState state;   // bağlantı yokken null
    private SessionState last;    // PC'nin son bildirdiği; kopunca da ses kararı ve değişim yazısı için kalır
    private boolean handleEnabled, hidden;
    private int volume = 100;     // yalnız bu yayın için

    GameQuickStrip(Game game, FrameLayout host, AndroidAudioRenderer audio, boolean showHandle) {
        this.game = game;
        this.audio = audio;
        handleEnabled = showHandle;
        float d = game.getResources().getDisplayMetrics().density;
        handle = new EdgeHandleView(host, game.getSharedPreferences("quick_strip", Context.MODE_PRIVATE), this::open);
        handle.setContentDescription(game.getString(R.string.myg_strip_open));
        handle.setElevation(9_999 * d);   // sonradan eklenen ekran tuşlarının da üstünde
        strip = new QuickStripView(game, this);
        strip.setElevation(10_000 * d);
        host.addView(strip, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));
        updateHandle();
        ModeLink.setSessionListener(this);
        onSession(ModeLink.session(), null);
    }

    void release() {
        handler.removeCallbacksAndMessages(null);
        strip.closeNow();
        ModeLink.clearSessionListener(this);
    }

    private void updateHandle() { handle.setVisibility(handleEnabled && !hidden ? View.VISIBLE : View.GONE); }

    void toggleHandle() {
        handleEnabled = !handleEnabled;
        updateHandle();
    }

    /** Resim içinde resimdeyken tutamak ve şerit gizlenir. */
    void setHidden(boolean hidden) {
        this.hidden = hidden;
        if (hidden) strip.closeNow();
        updateHandle();
    }

    /** @return şerit açıktı ve kapatıldı */
    boolean close() {
        boolean was = strip.isOpen();
        strip.close();
        return was;
    }

    /** Yayın bilerek bitiriliyor: PC bunu kopma sanıp 10 dakika beklemesin, ek ekrana hemen dönsün. */
    void endMirror() {
        if (state == null || !state.isMirrored()) return;
        last = null;   // ekran kapanırken "Ek ekran" yazısı çıkmasın
        ModeLink.setSession(SessionState.EXTEND, null, null);
    }

    private void open() {
        refresh();
        strip.open(handle.isOnRight());
    }

    // ---- PC'nin durumu ----

    @Override
    public void onSession(SessionState now, String replyTo) {
        state = now;
        if (now == null) {
            if (request.isPending()) toast(game.getString(R.string.myg_strip_no_pc));
            request.cancel();
        } else {
            request.finish(replyTo);
            if (SessionState.displayChanged(last, now)) toast(displayName(now));
            last = now;
            applyVolume();
        }
        if (!request.isPending()) handler.removeCallbacks(timeout);
        refresh();
    }

    @Override
    public void onSessionError(String replyTo, String message) {
        if (!request.finish(replyTo)) return;   // süresi dolmuştu, hata zaten yazıldı
        handler.removeCallbacks(timeout);
        fail(message);
    }

    private void onTimeout() {
        if (request.expire(SystemClock.uptimeMillis())) fail(game.getString(R.string.myg_strip_no_reply));
    }

    private void fail(String message) {
        toast(message);
        refresh();
    }

    private void toast(String text) { Toast.makeText(game, text, Toast.LENGTH_SHORT).show(); }

    private String displayName(SessionState s) {
        if (!s.isMirrored()) return game.getString(R.string.myg_strip_now_extend);
        SessionState.Screen screen = s.mirroredScreen();
        return screen == null || screen.primary ? game.getString(R.string.myg_strip_now_mirror) : screen.name;
    }

    private void applyVolume() { audio.setOutputVolume(last != null && last.mutesTablet() ? 0 : volume / 100f); }

    private void send(String display, String screen, String audioMode) {
        if (request.isPending()) return;
        String target = display != null ? display : audioMode;
        if (!request.start(ModeLink.setSession(display, screen, audioMode), target, SystemClock.uptimeMillis())) {
            fail(game.getString(R.string.myg_strip_no_pc));
            return;
        }
        handler.postDelayed(timeout, SessionRequest.TIMEOUT_MS);
        refresh();
    }

    // ---- Öğeler ----

    private void refresh() {
        List<Entry> entries = new ArrayList<>();
        SessionState s = state;
        for (Item i : QuickStripItems.visible(s != null, s == null ? 0 : s.audioModes.size(), game.allowChangeMouseMode, ModeLink.available())) {
            switch (i) {
                case DISPLAY:
                    entries.add(Entry.group(
                            option(SessionState.EXTEND, R.drawable.ic_strip_extend, R.string.myg_strip_extend, !s.isMirrored()).dimmed(!s.canSwitch),
                            option(SessionState.MIRROR, R.drawable.ic_strip_mirror, R.string.myg_strip_mirror, s.isMirrored()).dimmed(!s.canSwitch)));
                    break;
                case AUDIO:
                    List<Button> modes = new ArrayList<>();
                    for (String mode : s.audioModes) modes.add(audioOption(mode, mode.equals(s.audio)));
                    entries.add(Entry.group(modes.toArray(new Button[0])));
                    entries.add(Entry.slider(VOLUME, game.getString(R.string.myg_strip_volume), volume, !s.mutesTablet()));
                    break;
                case KEYBOARD:
                    entries.add(Entry.button(button(i.name(), R.drawable.ic_android_keyboard, R.string.myg_strip_keyboard)));
                    break;
                case MOUSE:
                    entries.add(Entry.button(button(i.name(), R.drawable.ic_strip_mouse, R.string.myg_strip_mouse)));
                    break;
                case ZOOM:
                    entries.add(Entry.button(button(i.name(), R.drawable.ic_zoom_toggle, R.string.myg_strip_zoom).active(game.isZoomModeEnabled())));
                    break;
                case WIN:
                    entries.add(Entry.button(button(i.name(), R.drawable.ic_strip_win, R.string.myg_strip_win)));
                    break;
                case ALT_TAB:
                    entries.add(Entry.button(button(i.name(), R.drawable.ic_strip_switch, R.string.myg_strip_alt_tab)));
                    break;
                case COPY_PASTE:
                    entries.add(Entry.group(button(COPY, R.drawable.ic_strip_copy, R.string.myg_strip_copy),
                            button(PASTE, R.drawable.ic_strip_paste, R.string.myg_strip_paste)));
                    break;
                case CHARGE:
                    entries.add(Entry.button(button(i.name(), R.drawable.ic_stat_charge, R.string.myg_strip_charge).active(game.isChargeOverlayEnabled())));
                    break;
                case DECK:
                    entries.add(Entry.button(button(i.name(), R.drawable.ic_strip_deck, R.string.myg_strip_deck)));
                    break;
                case DISCONNECT:
                    entries.add(Entry.button(button(i.name(), R.drawable.ic_strip_disconnect, R.string.game_menu_disconnect).danger()));
                    break;
            }
        }
        strip.setEntries(entries);
    }

    private Button button(String id, int icon, int label) { return new Button(id, icon, game.getString(label)); }

    private Button option(String id, int icon, int label, boolean active) {
        return button(id, icon, label).active(active).busy(request.isPendingFor(id));
    }

    private Button audioOption(String mode, boolean active) {
        if (SessionState.PC.equals(mode)) return option(mode, R.drawable.ic_computer, R.string.myg_strip_audio_pc, active);
        if (SessionState.TABLET.equals(mode)) return option(mode, R.drawable.ic_strip_tablet, R.string.myg_strip_audio_tablet, active);
        return option(mode, R.drawable.ic_strip_speaker, R.string.myg_strip_audio_both, active);
    }

    @Override
    public void onItem(String id) {
        switch (id) {
            case SessionState.EXTEND:
            case SessionState.MIRROR:
                if (state == null || id.equals(state.display)) return;
                if (!state.canSwitch) toast(game.getString(R.string.myg_strip_cannot_switch));
                else send(id, null, null);
                return;
            case SessionState.PC:
            case SessionState.TABLET:
            case SessionState.BOTH:
                if (state != null && !id.equals(state.audio)) send(null, null, id);
                return;
            case COPY:
                keys(KeyboardTranslator.VK_LCONTROL, KeyboardTranslator.VK_C);
                return;
            case PASTE:
                keys(KeyboardTranslator.VK_LCONTROL, KeyboardTranslator.VK_V);
                return;
            default:
                break;
        }
        Item item = Item.valueOf(id);
        if (item == Item.CHARGE) {   // açma kapama şeritte görünür, şerit açık kalır
            game.toggleChargeOverlay();
            refresh();
            return;
        }
        strip.close();
        switch (item) {
            case KEYBOARD: game.toggleKeyboard(); break;
            case MOUSE: game.selectMouseMode(game); break;
            case ZOOM: game.toggleZoomMode(); break;
            case WIN: keys(KeyboardTranslator.VK_LWIN); break;
            case ALT_TAB: keys(KeyboardTranslator.VK_LMENU, KeyboardTranslator.VK_TAB); break;
            case DECK: ModeLink.switchTo(ModeLink.DECK); break;
            case DISCONNECT: confirmDisconnect(); break;
            default: break;
        }
    }

    private void keys(int... codes) {
        short[] keys = new short[codes.length];
        for (int i = 0; i < codes.length; i++) keys[i] = (short) codes[i];
        strip.close();
        game.sendKeys(keys);
    }

    /** Birden çok PC ekranı varsa hangisinin yineleneceği seçilir. */
    @Override
    public boolean onItemLongPress(String id) {
        boolean display = SessionState.EXTEND.equals(id) || SessionState.MIRROR.equals(id);
        if (!display || state == null || !state.canSwitch || state.screens.size() < 2) return false;
        List<SessionState.Screen> screens = state.screens;
        String[] names = new String[screens.size()];
        int checked = -1;
        for (int i = 0; i < names.length; i++) {
            SessionState.Screen s = screens.get(i);
            names[i] = s.primary ? game.getString(R.string.myg_strip_primary_screen, s.name) : s.name;
            if (state.isMirrored() && s.id.equals(state.screen)) checked = i;
        }
        strip.close();
        new AlertDialog.Builder(game)
                .setTitle(R.string.myg_strip_pick_screen)
                .setSingleChoiceItems(names, checked, (dialog, which) -> {
                    dialog.dismiss();
                    send(SessionState.MIRROR, screens.get(which).id, null);
                })
                .setNegativeButton(R.string.cancel, null)
                .show();
        return true;
    }

    @Override
    public void onSlider(String id, int value) {
        volume = value;
        applyVolume();
    }

    @Override
    public void onAll() {
        strip.close();
        game.showGameMenu(null);
    }

    private void confirmDisconnect() {
        new AlertDialog.Builder(game)
                .setMessage(R.string.myg_strip_disconnect_confirm)
                .setPositiveButton(R.string.game_menu_disconnect, (dialog, which) -> game.disconnect())
                .setNegativeButton(R.string.cancel, null)
                .show();
    }
}
