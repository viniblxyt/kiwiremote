package com.kiwiremote.app

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent

/** Se o controle estava ligado, liga de novo depois que o celular reinicia ou o app é atualizado. */
class BootReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        if (Prefs.enabled(context)) {
            try { RemoteService.start(context) } catch (_: Exception) {}
        }
    }
}
