package dev.tokenchat.remote.service

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import androidx.core.app.RemoteInput
import dev.tokenchat.remote.TokenChatApp
import dev.tokenchat.remote.data.ConnState
import dev.tokenchat.remote.data.Target
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull

/**
 * Notification buttons → ops by `aid`, without opening the app. If the process was just started
 * for the broadcast, waits (inside goAsync's ~10s) for the socket to come up before sending.
 */
class NotificationActions : BroadcastReceiver() {
    override fun onReceive(ctx: Context, intent: Intent) {
        val app = ctx.applicationContext as TokenChatApp
        val done = goAsync()
        app.scope.launch {
            try { handle(app, intent) } finally { done.finish() }
        }
    }

    private suspend fun handle(app: TokenChatApp, i: Intent) {
        val store = app.store
        if (i.action == ACT_STOP_WATCH) { WatchService.pause(app); return }
        if (i.action == ACT_SWAP) {
            val n = i.getStringExtra(EXTRA_N) ?: return
            if (!awaitLive(app) || !store.swap(n))
                app.store.reduce(dev.tokenchat.remote.data.Msg.Swapped(n, "PC offline - not sent"))
            return   // the server's "swapped" answer replaces the notification
        }
        if (i.action == ACT_REPLY) {
            val tab = i.getIntExtra(EXTRA_TAB, -1)
            val text = RemoteInput.getResultsFromIntent(i)?.getCharSequence(Alerts.KEY_REPLY)?.toString()?.trim()
            if (tab < 0 || text.isNullOrEmpty()) return
            awaitLive(app)
            Alerts.replied(app, tab, text, store.send(tab, text))
            return
        }
        val aid = i.getIntExtra(EXTRA_AID, -1).takeIf { it >= 0 } ?: return
        val live = awaitLive(app)
        val sent = live && when (i.action) {
            ACT_PERMISSION -> store.permission(Target.ByAid(aid), i.getStringExtra(EXTRA_DECISION) ?: return)
            ACT_ANSWER -> store.answer(Target.ByAid(aid), mapOf((i.getStringExtra(EXTRA_QUESTION) ?: return) to (i.getStringExtra(EXTRA_LABEL) ?: return)))
            else -> return
        }
        val outcome = when {
            !sent -> "Not sent — PC offline"
            i.action == ACT_ANSWER -> "Answered: ${i.getStringExtra(EXTRA_LABEL)} ✓"
            i.getStringExtra(EXTRA_DECISION) == "Denied" -> "Denied ✕"
            else -> "Allowed ✓"
        }
        Alerts.settled(app, aid, outcome)
    }

    private suspend fun awaitLive(app: TokenChatApp): Boolean {
        if (app.connection.state.value is ConnState.Live) return true
        app.connection.retryNow()
        return withTimeoutOrNull(8_000) { app.connection.state.first { it is ConnState.Live } } != null
    }

    companion object {
        const val ACT_PERMISSION = "dev.tokenchat.remote.PERMISSION"
        const val ACT_ANSWER = "dev.tokenchat.remote.ANSWER"
        const val ACT_REPLY = "dev.tokenchat.remote.REPLY"
        const val ACT_STOP_WATCH = "dev.tokenchat.remote.STOP_WATCH"
        const val ACT_SWAP = "dev.tokenchat.remote.SWAP"
        private const val EXTRA_N = "n"
        private const val EXTRA_AID = "aid"
        private const val EXTRA_TAB = "tab"
        private const val EXTRA_DECISION = "decision"
        private const val EXTRA_QUESTION = "question"
        private const val EXTRA_LABEL = "label"

        fun permission(aid: Int, decision: String) = Intent(ACT_PERMISSION).putExtra(EXTRA_AID, aid).putExtra(EXTRA_DECISION, decision)
        fun answer(aid: Int, question: String, label: String) =
            Intent(ACT_ANSWER).putExtra(EXTRA_AID, aid).putExtra(EXTRA_QUESTION, question).putExtra(EXTRA_LABEL, label)
        fun reply(tab: Int) = Intent(ACT_REPLY).putExtra(EXTRA_TAB, tab)
        fun stopWatch() = Intent(ACT_STOP_WATCH)
        fun swap(n: String) = Intent(ACT_SWAP).putExtra(EXTRA_N, n)
    }
}
