package dev.tokenchat.remote.widget

import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProvider
import android.content.ComponentName
import android.content.Context
import android.widget.RemoteViews
import dev.tokenchat.remote.R
import dev.tokenchat.remote.TokenChatApp
import dev.tokenchat.remote.data.ConnState
import dev.tokenchat.remote.data.Limits
import dev.tokenchat.remote.service.Alerts
import kotlinx.coroutines.FlowPreview
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.debounce
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.launch

/** What the widget draws; saved on every change so a widget redrawn without a live process shows the last known. */
data class Glance(
    val pc: String, val online: Boolean, val running: Int, val waiting: Int,
    val account: String?, val five: Int, val fiveText: String, val seven: Int, val sevenText: String,
)

/**
 * Home-screen widget: the active account's 5h and 7d bars and "2 running · 1 waiting"; a tap opens the app.
 * Plain RemoteViews, no Glance dependency. Fed by [start] while the process lives; [onUpdate] redraws the saved copy.
 */
class UsageWidget : AppWidgetProvider() {
    override fun onUpdate(ctx: Context, mgr: AppWidgetManager, ids: IntArray) {
        val g = load(ctx)
        for (id in ids) mgr.updateAppWidget(id, views(ctx, g))
    }

    companion object {
        private const val PREFS = "tokenchat.widget"

        @OptIn(FlowPreview::class)
        fun start(app: TokenChatApp) {
            app.scope.launch {
                combine(app.store.usage, app.store.tabs, app.store.attention, app.connection.state, app.paired) { usage, tabs, att, conn, p ->
                    val a = usage.firstOrNull { it.active }
                    Glance(
                        pc = p?.name ?: "PC", online = conn is ConnState.Live,
                        running = tabs.count { it.working },
                        waiting = tabs.count { it.waiting }.coerceAtLeast(att.size),
                        account = a?.n,
                        five = a?.let { Limits.pct(it.five).toInt() } ?: 0, fiveText = a?.let { "5h ${it.five.pct}  ·  ${it.five.resetsIn}" } ?: "5h -",
                        seven = a?.let { Limits.pct(it.seven).toInt() } ?: 0, sevenText = a?.let { "7d ${it.seven.pct}  ·  ${it.seven.resetsIn}" } ?: "7d -",
                    )
                }.distinctUntilChanged().debounce(1_000).collect { g -> save(app, g); push(app, g) }
            }
        }

        private fun push(ctx: Context, g: Glance) {
            val mgr = AppWidgetManager.getInstance(ctx)
            val ids = mgr.getAppWidgetIds(ComponentName(ctx, UsageWidget::class.java))
            if (ids.isNotEmpty()) mgr.updateAppWidget(ids, views(ctx, g))
        }

        fun views(ctx: Context, g: Glance) = RemoteViews(ctx.packageName, R.layout.widget_usage).apply {
            setTextViewText(R.id.w_title, g.pc + (g.account?.let { " · account $it" } ?: "") + if (g.online) "" else " · offline")
            setTextViewText(R.id.w_five, g.fiveText)
            setProgressBar(R.id.w_five_bar, 100, g.five.coerceIn(0, 100), false)
            setTextViewText(R.id.w_seven, g.sevenText)
            setProgressBar(R.id.w_seven_bar, 100, g.seven.coerceIn(0, 100), false)
            val parts = listOfNotNull(g.running.takeIf { it > 0 }?.let { "$it running" }, g.waiting.takeIf { it > 0 }?.let { "$it waiting" })
            setTextViewText(R.id.w_sessions, parts.ifEmpty { listOf("idle") }.joinToString("  ·  "))
            setOnClickPendingIntent(R.id.w_root, Alerts.openChat(ctx, null))
        }

        private fun save(ctx: Context, g: Glance) {
            ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit()
                .putString("pc", g.pc).putBoolean("online", g.online).putInt("running", g.running).putInt("waiting", g.waiting)
                .putString("account", g.account).putInt("five", g.five).putString("fiveText", g.fiveText)
                .putInt("seven", g.seven).putString("sevenText", g.sevenText).apply()
        }

        private fun load(ctx: Context): Glance {
            val p = ctx.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
            return Glance(
                p.getString("pc", "TokenChat")!!, false, p.getInt("running", 0), p.getInt("waiting", 0),
                p.getString("account", null), p.getInt("five", 0), p.getString("fiveText", "5h -")!!,
                p.getInt("seven", 0), p.getString("sevenText", "7d -")!!,
            )
        }
    }
}
