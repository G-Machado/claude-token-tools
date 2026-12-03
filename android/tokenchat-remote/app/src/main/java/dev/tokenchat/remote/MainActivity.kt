package dev.tokenchat.remote

import android.Manifest
import android.content.Intent
import android.os.Build
import androidx.activity.result.contract.ActivityResultContracts
import dev.tokenchat.remote.service.Alerts
import dev.tokenchat.remote.service.WatchService
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import dev.tokenchat.remote.data.PairPayload
import dev.tokenchat.remote.ui.AppRoot
import dev.tokenchat.remote.ui.theme.TokenChatTheme

class MainActivity : ComponentActivity() {
    /** A `tokenchat://pair?...` link (deep link or QR opened by another app), until it is used. */
    private var pairLink by mutableStateOf<PairPayload?>(null)
    /** A tab to open, from a notification tap, until AppRoot has navigated to it. */
    private var openTab by mutableStateOf<Int?>(null)
    /** Content another app shared in, until a session is picked for it (or the picker is dismissed). */
    private var shared by mutableStateOf<dev.tokenchat.remote.ui.Shared?>(null)
    /** Launcher shortcuts: open the New-session sheet / the first card waiting on the user. */
    private var newSession by mutableStateOf(false)
    private var needsYou by mutableStateOf(false)
    private val askNotify = registerForActivityResult(ActivityResultContracts.RequestPermission()) { }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        pairLink = linkOf(intent)
        openTab = tabOf(intent)
        if (savedInstanceState == null) shortcutOf(intent)
        if (savedInstanceState == null) shared = dev.tokenchat.remote.ui.Shared.of(intent)
        val app = application as TokenChatApp
        if (Build.VERSION.SDK_INT >= 33 && !Alerts.canPost(this)) askNotify.launch(Manifest.permission.POST_NOTIFICATIONS)
        setContent {
            val pc by app.colors.collectAsStateWithLifecycle()
            val s by app.settings.value.collectAsStateWithLifecycle()
            TokenChatTheme(if (s.theme == "builtin") dev.tokenchat.remote.ui.theme.TokenColors.Fallback else pc, s.textScale) { AppRoot(app, pairLink, onPairLinkUsed = { pairLink = null }, openTab = openTab, onTabOpened = { openTab = null },
                shared = shared, onSharedUsed = { shared = null },
                newSession = newSession, onNewSessionUsed = { newSession = false },
                needsYou = needsYou, onNeedsYouUsed = { needsYou = false }) }
        }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        linkOf(intent)?.let { pairLink = it }
        tabOf(intent)?.let { openTab = it }
        shortcutOf(intent)
        dev.tokenchat.remote.ui.Shared.of(intent)?.let { shared = it }
    }

    override fun onStart() {
        super.onStart()
        WatchService.opened()
        (application as TokenChatApp).foreground.value = true
        (application as TokenChatApp).connection.retryNow()   // back on screen: don't sit out the backoff
    }

    override fun onStop() {
        val app = application as TokenChatApp
        app.foreground.value = false
        WatchService.leaving(app)   // still allowed to start a foreground service this close to visible
        super.onStop()
    }

    private fun tabOf(i: Intent?) = i?.takeIf { it.hasExtra(Alerts.EXTRA_TAB) }?.getIntExtra(Alerts.EXTRA_TAB, 0)

    private fun shortcutOf(i: Intent?) {
        when (i?.action) {
            dev.tokenchat.remote.service.Shortcuts.ACTION_NEW -> newSession = true
            dev.tokenchat.remote.service.Shortcuts.ACTION_NEEDS -> needsYou = true
        }
    }

    private fun linkOf(i: Intent?) = i?.data?.toString()?.let(PairPayload::parse)
}
