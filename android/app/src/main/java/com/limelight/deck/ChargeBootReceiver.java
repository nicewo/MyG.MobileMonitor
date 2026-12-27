package com.limelight.deck;

import android.content.BroadcastReceiver;
import android.content.Context;
import android.content.Intent;

/** Cihaz açılınca ya da uygulama güncellenince şarj servisini geri açar; olmazsa uygulama açılınca yeniden denenir. */
public final class ChargeBootReceiver extends BroadcastReceiver {
    @Override public void onReceive(Context context, Intent intent) {
        String action = intent == null ? null : intent.getAction();
        if (Intent.ACTION_BOOT_COMPLETED.equals(action) || Intent.ACTION_MY_PACKAGE_REPLACED.equals(action))
            ChargeLinkService.startIfWanted(context, false);
    }
}
