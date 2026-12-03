package dev.tokenchat.remote.service

import android.app.Activity
import android.app.PendingIntent
import android.content.Intent
import android.os.Build
import android.os.Bundle
import android.service.quicksettings.Tile
import android.service.quicksettings.TileService
import android.widget.Toast
import dev.tokenchat.remote.MainActivity
import dev.tokenchat.remote.TokenChatApp
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.launch

/**
 * Quick Settings tile: "Needs you · 2" while permissions or questions wait. Tap opens the first one's tab;
 * long-press opens [StopWatchActivity] (Android sends a tile's long-press to its preferences activity).
 */
class NeedsTile : TileService() {
    private var job: Job? = null

    override fun onStartListening() {
        val app = application as TokenChatApp
        job?.cancel()
        job = app.scope.launch {
            combine(app.store.attention, app.store.tabs) { att, tabs -> att.size.coerceAtLeast(tabs.count { it.waiting }) }
                .collect { n -> qsTile?.let { t -> render(t, n) } }
        }
    }

    override fun onStopListening() { job?.cancel(); job = null }

    private fun render(t: Tile, n: Int) {
        t.state = if (n > 0) Tile.STATE_ACTIVE else Tile.STATE_INACTIVE
        t.label = "Needs you"
        if (Build.VERSION.SDK_INT >= 29) t.subtitle = if (n > 0) "$n waiting" else "nothing waiting"
        t.updateTile()
    }

    override fun onClick() {
        val app = application as TokenChatApp
        val tab = app.store.attention.value.firstNotNullOfOrNull { it.tab } ?: app.store.tabs.value.firstOrNull { it.waiting }?.id
        val i = Intent(this, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_SINGLE_TOP)
        if (tab != null) i.putExtra(Alerts.EXTRA_TAB, tab)
        if (Build.VERSION.SDK_INT >= 34)
            startActivityAndCollapse(PendingIntent.getActivity(this, 40_000, i, PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE))
        else @Suppress("DEPRECATION") startActivityAndCollapse(i)
    }
}

/** The tile's long-press: stop watching until the app is opened again, then vanish. */
class StopWatchActivity : Activity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        WatchService.pause(application as TokenChatApp)
        Toast.makeText(this, "Stopped watching until you open TokenChat", Toast.LENGTH_SHORT).show()
        finish()
    }
}
