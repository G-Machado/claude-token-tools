package dev.tokenchat.remote.service

import android.app.ForegroundServiceStartNotAllowedException
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.os.Build
import android.os.IBinder
import androidx.core.app.NotificationCompat
import androidx.core.app.ServiceCompat
import androidx.core.content.ContextCompat
import dev.tokenchat.remote.R
import dev.tokenchat.remote.TokenChatApp
import dev.tokenchat.remote.data.ConnState
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.launch

/**
 * Background mode "auto": a foreground service (type remoteMessaging) that keeps the process, and so
 * the one socket, alive while any session is running or waiting. It shows a quiet ongoing
 * notification ("Home PC · 2 running") with Stop watching, and stops itself after a minute with
 * nothing active. Started when the app leaves the screen ([leaving]); Android 12+ refuses a
 * background start, so the app also tries when activity begins while it is still visible.
 */
class WatchService : Service() {
    private var job: Job? = null

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        val app = application as TokenChatApp
        ServiceCompat.startForeground(this, Alerts.ID_WATCH, note(app, "Connecting…"),
            if (Build.VERSION.SDK_INT >= 34) ServiceInfo.FOREGROUND_SERVICE_TYPE_REMOTE_MESSAGING else 0)
        if (job == null) job = app.scope.launch {
            var idleSince = 0L
            combine(app.store.tabs, app.store.attention, app.connection.state) { tabs, att, conn ->
                Watch(tabs.count { it.working }, tabs.count { it.waiting }.coerceAtLeast(att.size), conn,
                    tabs.filter { it.working }.map { t -> t.title.ifEmpty { "Session" } + " — " + (t.step ?: "thinking…") })
            }.collect { (running, waiting, conn, steps) ->
                val nm = getSystemService(android.app.NotificationManager::class.java)
                nm.notify(Alerts.ID_WATCH, note(app, summary(app, running, waiting, conn), steps))
                if (running + waiting > 0 || conn !is ConnState.Live) { idleSince = 0; return@collect }
                if (idleSince == 0L) {
                    idleSince = System.currentTimeMillis()
                    app.scope.launch {
                        delay(IDLE_MS)
                        if (idleSince != 0L && System.currentTimeMillis() - idleSince >= IDLE_MS) stopSelf()
                    }
                }
            }
        }
        return START_STICKY
    }

    override fun onDestroy() { job?.cancel(); job = null; super.onDestroy() }

    private fun summary(app: TokenChatApp, running: Int, waiting: Int, conn: ConnState): String {
        val pc = app.paired.value?.name ?: "PC"
        if (conn !is ConnState.Live) return "$pc · reconnecting"
        val parts = listOfNotNull(
            running.takeIf { it > 0 }?.let { "$it running" },
            waiting.takeIf { it > 0 }?.let { "$it waiting" },
        )
        return "$pc · " + parts.ifEmpty { listOf("idle") }.joinToString(" · ")
    }

    /** Live progress: one line per running tab, "title — Read Store.kt", the first also as the collapsed text. */
    private fun note(ctx: Context, text: String, steps: List<String> = emptyList()) =
        NotificationCompat.Builder(ctx, Alerts.CH_WATCH)
            .setSmallIcon(R.drawable.ic_stat_tokenchat)
            .setContentTitle(text)
            .apply {
                if (steps.isNotEmpty()) {
                    setContentText(steps.first())
                    setStyle(NotificationCompat.InboxStyle().also { s -> steps.take(5).forEach(s::addLine) })
                }
            }
            .setOngoing(true).setSilent(true)
            .setForegroundServiceBehavior(NotificationCompat.FOREGROUND_SERVICE_IMMEDIATE)
            .setContentIntent(Alerts.openChat(ctx, null))
            .addAction(0, "Stop watching", PendingIntent.getBroadcast(ctx, 7,
                NotificationActions.stopWatch().setClass(ctx, NotificationActions::class.java), PendingIntent.FLAG_IMMUTABLE))
            .build()

    private data class Watch(val running: Int, val waiting: Int, val conn: ConnState, val steps: List<String>)

    companion object {
        private const val IDLE_MS = 60_000L
        /** "Stop watching" lasts until the app is opened again. */
        @Volatile private var paused = false

        fun active(app: TokenChatApp) =
            app.store.tabs.value.any { it.working || it.waiting } || app.store.attention.value.isNotEmpty()

        /** The app left the screen: watch if anything is running or waiting. */
        fun leaving(app: TokenChatApp) { if (!paused && app.settings.value.value.background != "off" && app.paired.value != null && active(app)) start(app) }

        /** The app came back: clears a Stop-watching pause. */
        fun opened() { paused = false }

        fun pause(app: TokenChatApp) { paused = true; app.stopService(Intent(app, WatchService::class.java)) }

        fun start(ctx: Context) {
            try { ContextCompat.startForegroundService(ctx, Intent(ctx, WatchService::class.java)) }
            catch (e: IllegalStateException) {
                // background start refused (Android 12+, not battery-exempt): the next leaving() retries
                if (Build.VERSION.SDK_INT >= 31 && e is ForegroundServiceStartNotAllowedException) return
                throw e
            }
        }
    }
}
