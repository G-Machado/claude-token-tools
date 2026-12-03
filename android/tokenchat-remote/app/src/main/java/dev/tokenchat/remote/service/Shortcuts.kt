package dev.tokenchat.remote.service

import android.content.Intent
import androidx.core.content.pm.ShortcutInfoCompat
import androidx.core.content.pm.ShortcutManagerCompat
import androidx.core.graphics.drawable.IconCompat
import dev.tokenchat.remote.MainActivity
import dev.tokenchat.remote.R
import dev.tokenchat.remote.TokenChatApp
import dev.tokenchat.remote.data.TabInfo
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch

/**
 * Launcher long-press: static "New session" / "Needs you" (res/xml/shortcuts.xml) plus the most recently
 * active sessions as dynamic shortcuts, republished only when that short list changes (ids or titles).
 */
object Shortcuts {
    const val ACTION_NEW = "dev.tokenchat.remote.NEW_SESSION"
    const val ACTION_NEEDS = "dev.tokenchat.remote.NEEDS_YOU"
    private const val RECENT = 3

    /** The [n] most recently active tabs, newest first (ISO timestamps sort as strings). */
    fun recent(tabs: List<TabInfo>, n: Int = RECENT): List<TabInfo> =
        tabs.sortedByDescending { it.last ?: "" }.take(n)

    fun start(app: TokenChatApp) {
        app.scope.launch {
            app.store.tabs
                .map { recent(it).map { t -> t.id to t.title } }
                .distinctUntilChanged()
                .collect { list -> runCatching { publish(app, list) } }
        }
    }

    private fun publish(app: TokenChatApp, list: List<Pair<Int, String>>) {
        if (list.isEmpty()) return   // offline or no tabs: keep the last set rather than blanking the menu
        val icon = IconCompat.createWithResource(app, R.mipmap.ic_launcher)
        val infos = list.mapIndexed { rank, (id, title) ->
            ShortcutInfoCompat.Builder(app, "tab-$id")
                .setShortLabel(title.ifBlank { "Session $id" }.take(24))
                .setLongLabel(title.ifBlank { "Session $id" }.take(40))
                .setIcon(icon)
                .setRank(rank)
                .setIntent(Intent(app, MainActivity::class.java).setAction(Intent.ACTION_VIEW).putExtra(Alerts.EXTRA_TAB, id))
                .build()
        }
        ShortcutManagerCompat.setDynamicShortcuts(app, infos)
    }
}
