package dev.tokenchat.remote.service

import android.Manifest
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat
import androidx.core.app.RemoteInput
import androidx.core.content.ContextCompat
import dev.tokenchat.remote.MainActivity
import dev.tokenchat.remote.R
import dev.tokenchat.remote.TokenChatApp
import dev.tokenchat.remote.data.Msg
import dev.tokenchat.remote.data.Pending
import dev.tokenchat.remote.data.Row
import kotlinx.coroutines.flow.filterIsInstance
import kotlinx.coroutines.launch

/**
 * Notifications, fed by the shared [dev.tokenchat.remote.data.Store]:
 * - "Needs you" (heads-up): one per pending permission/question, keyed by `aid`, with Allow/Deny or
 *   up to 3 option actions; cancelled when the item leaves the attention feed (answered anywhere).
 * - "Turn finished": the snippet plus an inline reply that sends the next prompt.
 * Both are skipped while the app is on screen: the Needs-you strip and the chat already show them.
 */
object Alerts {
    const val CH_WATCH = "watch"
    const val CH_NEEDS = "needs"
    const val CH_TURNS = "turns"
    const val ID_WATCH = 1
    const val KEY_REPLY = "reply"
    const val EXTRA_TAB = "tab"

    fun needsId(aid: Int) = 10_000 + aid
    fun turnId(tab: Int) = 20_000 + tab

    /** aids answered from a notification: their "Allowed ✓" stays until it times out instead of vanishing. */
    private val acted = HashSet<Int>()
    private val posted = HashSet<Int>()

    fun channels(ctx: Context) {
        val nm = ctx.getSystemService(NotificationManager::class.java)
        nm.createNotificationChannels(listOf(
            NotificationChannel(CH_NEEDS, "Needs you", NotificationManager.IMPORTANCE_HIGH)
                .apply { description = "A session is waiting for a permission or an answer" },
            NotificationChannel(CH_TURNS, "Turn finished", NotificationManager.IMPORTANCE_DEFAULT)
                .apply { description = "A session finished its turn" },
            NotificationChannel(LimitAlerts.CH_LIMITS, "Plan limits", NotificationManager.IMPORTANCE_HIGH)
                .apply { description = "The active account's 5-hour window at 75% and 90%" },
            NotificationChannel(CH_WATCH, "Watching", NotificationManager.IMPORTANCE_MIN)
                .apply { description = "Keeps the connection to the PC open while sessions run"; setShowBadge(false) },
        ))
    }

    fun canPost(ctx: Context) = Build.VERSION.SDK_INT < 33 ||
        ContextCompat.checkSelfPermission(ctx, Manifest.permission.POST_NOTIFICATIONS) == PackageManager.PERMISSION_GRANTED

    /** Starts the collectors; call once from Application.onCreate. */
    fun start(app: TokenChatApp) {
        channels(app)
        app.scope.launch {
            app.store.attention.collect { list ->
                val now = list.mapTo(HashSet()) { it.aid }
                for (aid in posted.toList()) if (aid !in now) {
                    posted.remove(aid)
                    if (!acted.remove(aid)) NotificationManagerCompat.from(app).cancel(needsId(aid))
                }
                if (app.foreground.value || !app.settings.value.value.alertNeeds) return@collect
                for (p in list) if (p.aid !in posted) { posted.add(p.aid); needs(app, p) }
            }
        }
        app.scope.launch {
            // back on screen: the strip takes over, so drop the heads-up copies
            app.foreground.collect { fg -> if (fg) { val nm = NotificationManagerCompat.from(app); posted.forEach { nm.cancel(needsId(it)) }; posted.clear() } }
        }
        app.scope.launch {
            app.store.events.filterIsInstance<Msg.TurnDone>().collect { t -> if (!app.foreground.value && app.settings.value.value.alertTurns) turn(app, t) }
        }
    }

    fun openChat(ctx: Context, tab: Int?): PendingIntent {
        val i = Intent(ctx, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP or Intent.FLAG_ACTIVITY_CLEAR_TOP)
        if (tab != null) i.putExtra(EXTRA_TAB, tab)
        return PendingIntent.getActivity(ctx, tab ?: -1, i, PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE)
    }

    /** Allow / Deny / option / reply. Locked phone: the system asks for unlock before it fires. */
    private fun action(ctx: Context, req: Int, label: String, i: Intent, mutable: Boolean = false) =
        NotificationCompat.Action.Builder(0, label,
            PendingIntent.getBroadcast(ctx, req, i.setClass(ctx, NotificationActions::class.java),
                PendingIntent.FLAG_UPDATE_CURRENT or (if (mutable) PendingIntent.FLAG_MUTABLE else PendingIntent.FLAG_IMMUTABLE)))
            .setAuthenticationRequired(true)   // every action runs something on the PC: unlock the phone first (Android 12+)

    private fun base(ctx: Context, channel: String, tab: Int?) =
        NotificationCompat.Builder(ctx, channel)
            .setSmallIcon(R.drawable.ic_stat_tokenchat)
            .setContentIntent(openChat(ctx, tab))
            .setAutoCancel(true)
            .apply { if (tab != null) setGroup("tab-$tab") }

    private fun who(title: String?, project: String?) = listOfNotNull(title, project).joinToString(" · ").ifEmpty { "Session" }

    fun needs(ctx: Context, p: Pending) {
        if (!canPost(ctx)) return
        val b = base(ctx, CH_NEEDS, p.tab)
            .setPriority(NotificationCompat.PRIORITY_HIGH)
            .setCategory(NotificationCompat.CATEGORY_MESSAGE)
            .setSubText(who(p.title, p.project))
        val req = needsId(p.aid) * 8
        when (val r = p.row) {
            is Row.Permission -> {
                b.setContentTitle("Allow ${r.tool}?")
                    .setContentText(r.summary ?: r.tool)
                    .setStyle(NotificationCompat.BigTextStyle().bigText(listOfNotNull(r.summary, r.diffNote).joinToString("\n")))
                b.addAction(action(ctx, req, "Allow", NotificationActions.permission(p.aid, "Allowed")).build())
                b.addAction(action(ctx, req + 1, "Deny", NotificationActions.permission(p.aid, "Denied")).build())
            }
            is Row.QuestionRow -> {
                val q = r.questions.firstOrNull()
                b.setContentTitle(q?.header ?: "Question").setContentText(q?.text ?: "A session asks you something")
                    .setStyle(NotificationCompat.BigTextStyle().bigText(q?.text ?: ""))
                if (q != null && r.questions.size == 1 && !q.multi && q.options.size in 1..3)
                    q.options.forEachIndexed { n, o ->
                        b.addAction(action(ctx, req + n, (if (o.recommended) "★ " else "") + o.label, NotificationActions.answer(p.aid, q.text, o.label)).build())
                    }
                else b.addAction(NotificationCompat.Action.Builder(0, "Answer", openChat(ctx, p.tab)).build())
            }
            else -> b.setContentTitle("Needs you").setContentText(who(p.title, p.project))
        }
        NotificationManagerCompat.from(ctx).notify(needsId(p.aid), b.build())
    }

    /** After an action: replace the buttons with the outcome, then let it time out. */
    fun settled(ctx: Context, aid: Int, text: String) {
        if (!canPost(ctx)) return
        acted.add(aid)
        NotificationManagerCompat.from(ctx).notify(needsId(aid),
            base(ctx, CH_NEEDS, null).setContentTitle(text).setSilent(true).setTimeoutAfter(4_000).build())
    }

    fun turn(ctx: Context, t: Msg.TurnDone) {
        if (!canPost(ctx) || t.tab == null) return
        val reply = action(ctx, turnId(t.tab) * 8, "Reply", NotificationActions.reply(t.tab), mutable = true)
            .addRemoteInput(RemoteInput.Builder(KEY_REPLY).setLabel("Next prompt").build())
            .setAllowGeneratedReplies(false)
            .build()
        val b = base(ctx, CH_TURNS, t.tab)
            .setContentTitle(if (t.error) "Turn failed · ${who(t.title, null)}" else who(t.title, null))
            .setContentText(t.snippet ?: "Turn finished")
            .setSubText(t.project)
            .setStyle(NotificationCompat.BigTextStyle().bigText(t.snippet ?: "Turn finished"))
            .addAction(reply)
        NotificationManagerCompat.from(ctx).notify(turnId(t.tab), b.build())
    }

    /** The inline reply's outcome replaces the spinner Android shows after a RemoteInput send. */
    fun replied(ctx: Context, tab: Int, text: String, sent: Boolean) {
        if (!canPost(ctx)) return
        NotificationManagerCompat.from(ctx).notify(turnId(tab),
            base(ctx, CH_TURNS, tab).setContentTitle(if (sent) "Sent" else "Queued — sends when back online")
                .setContentText(text).setSilent(true).setTimeoutAfter(if (sent) 3_000 else 0).build())
    }
}
