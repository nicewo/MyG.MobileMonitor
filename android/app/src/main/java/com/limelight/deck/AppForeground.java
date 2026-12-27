package com.limelight.deck;

import android.app.Activity;
import android.app.Application;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;

import androidx.annotation.NonNull;
import androidx.annotation.Nullable;

/**
 * Uygulamanın bir ekranı görünüyor mu. Şarj servisi yalnız görünürken başlatılır (Android arka plandan başlatmayı engeller).
 * Servis süreci canlı tuttuğu için, Deck açıkken arka plana geçilince mod oturumu da burada kapatılır; dönünce yeniden açılır.
 */
public final class AppForeground implements Application.ActivityLifecycleCallbacks {
    /** Ekran döndürmede bir an hiç ekran kalmaz; bu kadar beklenir. */
    private static final long LEAVE_MS = 1_000;
    private static boolean visible;

    private final Handler handler = new Handler(Looper.getMainLooper());
    private final Runnable leave = () -> { visible = false; ModeLink.suspend(); };
    private int started;
    private boolean opened;

    static boolean isVisible() { return visible; }

    @Override public void onActivityStarted(@NonNull Activity a) {
        started++;
        handler.removeCallbacks(leave);
        if (visible) return;
        visible = opened = true;
        ModeLink.resume();
    }

    @Override public void onActivityResumed(@NonNull Activity a) {
        ChargeLinkService.startIfWanted(a, opened);
        opened = false;
    }

    @Override public void onActivityStopped(@NonNull Activity a) {
        if (--started == 0) handler.postDelayed(leave, LEAVE_MS);
    }

    @Override public void onActivityCreated(@NonNull Activity a, @Nullable Bundle state) { }
    @Override public void onActivityPaused(@NonNull Activity a) { }
    @Override public void onActivitySaveInstanceState(@NonNull Activity a, @NonNull Bundle state) { }
    @Override public void onActivityDestroyed(@NonNull Activity a) { }
}
