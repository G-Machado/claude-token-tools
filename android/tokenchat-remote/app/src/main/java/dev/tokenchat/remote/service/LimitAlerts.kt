package dev.tokenchat.remote.service

import android.app.PendingIntent
import android.content.Context
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat
import dev.tokenchat.remote.R
import dev.tokenchat.remote.TokenChatApp
import dev.tokenchat.remote.data.Account
import dev.tokenchat.remote.data.Limits
import dev.tokenchat.remote.data.Msg
import kotlinx.coroutines.flow.filterIsInstance
import kotlinx.coroutines.launch

/**
 * "5h limit at 90%" when the active plan account crosses 75% or 90% of its 5-hour window, with
 * "Swap to account N" when another signed-in account has room. Posted even while the app is on screen:
 * nothing else on the phone says it. The swap's answer ([Msg.Swapped]) replaces the notification.
 */
object LimitAlerts {
    const val CH_LIMITS = "limits"
    const val ID_LIMIT = 3
    /** Told band per account `n`; lives with the process, so a restart may repeat one alert. */
    private val told = HashMap<String, Int>()

    fun start(app: TokenChatApp) {
        app.scope.launch {
            app.store.usage.collect { accounts ->
                val a = accounts.firstOrNull { it.active } ?: return@collect
                val (now, alert) = Limits.step(told[a.n] ?: 0, Limits.pct(a.five))
                told[a.n] = now
                if (alert != null && app.settings.value.value.alertLimits) post(app, a, Limits.spare(accounts))
            }
        }
        app.scope.launch {
            app.store.events.filterIsInstance<Msg.Swapped>().collect { s ->
                if (!Alerts.canPost(app)) return@collect
                NotificationManagerCompat.from(app).notify(ID_LIMIT, base(app)
                    .setContentTitle(when {
                        s.error != null -> if (s.auto) "PC auto-switch failed" else "Swap failed"
                        s.auto -> "PC auto-switched to account ${s.n}"
                        else -> "Switched to account ${s.n}"
                    })
                    .setContentText(s.error ?: s.detail ?: "New prompts run on account ${s.n}")
                    .setSilent(true).setTimeoutAfter(if (s.error == null) 6_000 else 0).build())
            }
        }
    }

    private fun base(ctx: Context) = NotificationCompat.Builder(ctx, CH_LIMITS)
        .setSmallIcon(R.drawable.ic_stat_tokenchat)
        .setContentIntent(Alerts.openChat(ctx, null))
        .setAutoCancel(true)

    private fun post(ctx: Context, a: Account, spare: Account?) {
        if (!Alerts.canPost(ctx)) return
        val pct = Limits.pct(a.five).toInt()
        val b = base(ctx)
            .setPriority(NotificationCompat.PRIORITY_HIGH)
            .setContentTitle("5h limit at $pct% · account ${a.n}")
            .setContentText(buildString {
                if (a.five.resetsIn.isNotEmpty()) append("Resets in ${a.five.resetsIn}")
                append(if (spare != null) ". Account ${spare.n} is at ${spare.five.pct}." else ". No spare account has room.")
            })
        if (spare != null)
            b.addAction(0, "Swap to account ${spare.n}", PendingIntent.getBroadcast(ctx, 30_000,
                NotificationActions.swap(spare.n).setClass(ctx, NotificationActions::class.java),
                PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE))
        NotificationManagerCompat.from(ctx).notify(ID_LIMIT, b.build())
    }
}
