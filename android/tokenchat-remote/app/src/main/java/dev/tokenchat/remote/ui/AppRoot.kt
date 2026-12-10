package dev.tokenchat.remote.ui

import kotlinx.coroutines.flow.first
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.navigation.NavType
import androidx.navigation.compose.NavHost
import androidx.navigation.compose.composable
import androidx.navigation.compose.rememberNavController
import androidx.navigation.navArgument
import dev.tokenchat.remote.TokenChatApp
import dev.tokenchat.remote.data.PairPayload

/** Pair until a token is stored; then Sessions ⇄ Chat, with the New-session sheet over Sessions. */
@Composable
fun AppRoot(
    app: TokenChatApp, pairLink: PairPayload?, onPairLinkUsed: () -> Unit, openTab: Int? = null, onTabOpened: () -> Unit = {},
    shared: Shared? = null, onSharedUsed: () -> Unit = {},
    newSession: Boolean = false, onNewSessionUsed: () -> Unit = {},
    needsYou: Boolean = false, onNeedsYouUsed: () -> Unit = {},
) {
    val paired by app.paired.collectAsStateWithLifecycle()
    if (paired == null || pairLink != null) {
        PairScreen(app, pairLink, onDone = onPairLinkUsed)
        return
    }
    val nav = rememberNavController()
    var sheet by remember { mutableStateOf(false) }
    // a share waits here between the picker and the chat that takes it
    var delivering by remember { mutableStateOf<Pair<Int, Shared>?>(null) }
    // the section bar swaps sections without stacking them: Back from any section lands on Sessions
    val section: (Section) -> Unit = { s ->
        when (s) {
            Section.Sessions -> nav.popBackStack("sessions", inclusive = false)
            Section.Manager -> nav.navigate("org") { popUpTo("sessions"); launchSingleTop = true }
            Section.History -> nav.navigate("history") { popUpTo("sessions"); launchSingleTop = true }
        }
    }
    NavHost(nav, startDestination = "sessions") {
        composable("sessions") {
            SessionsScreen(app, onOpen = { nav.navigate("chat/$it") { launchSingleTop = true } }, onNew = { sheet = true },
                onSettings = { nav.navigate("settings") { launchSingleTop = true } },
                onOrg = { nav.navigate("org") { launchSingleTop = true } },
                onHistory = { nav.navigate("history") { launchSingleTop = true } })
        }
        composable("history") {
            HistoryScreen(app, onBack = { nav.popBackStack() }, onOpen = { nav.navigate("chat/$it") { launchSingleTop = true } }, onSection = section)
        }
        composable("org") {
            ManagerScreen(app, onBack = { nav.popBackStack() }, onOpen = { nav.navigate("chat/$it") { launchSingleTop = true } }, onSection = section)
        }
        composable("settings") {
            SettingsScreen(app, onBack = { nav.popBackStack() })
        }
        composable("chat/{tab}", arguments = listOf(navArgument("tab") { type = NavType.IntType })) { e ->
            val tab = e.arguments?.getInt("tab") ?: 0
            ChatScreen(app, tab, onBack = { nav.popBackStack() },
                incoming = delivering?.takeIf { it.first == tab }?.second, onIncomingUsed = { delivering = null },
                // switching replaces this chat, so Back still lands on Sessions
                onSwitch = { nav.navigate("chat/$it") { popUpTo("sessions"); launchSingleTop = true } })
        }
    }
    LaunchedEffect(openTab) {
        openTab?.let { nav.navigate("chat/$it") { launchSingleTop = true }; onTabOpened() }
    }
    LaunchedEffect(newSession) { if (newSession) { nav.popBackStack("sessions", false); sheet = true; onNewSessionUsed() } }
    LaunchedEffect(needsYou) {
        if (!needsYou) return@LaunchedEffect
        // a cold start has no cards yet: give the socket a few seconds to deliver them, else stay on Sessions
        val first = kotlinx.coroutines.withTimeoutOrNull(6_000) { app.store.attention.first { it.isNotEmpty() } }?.firstOrNull()?.tab
        if (first != null) nav.navigate("chat/$first") { launchSingleTop = true } else nav.popBackStack("sessions", false)
        onNeedsYouUsed()
    }
    BatteryNotice(app)
    if (shared != null) SharePicker(app, shared, onDismiss = onSharedUsed, onPick = { tab ->
        delivering = tab to shared
        onSharedUsed()
        nav.navigate("chat/$tab") { launchSingleTop = true }
    })
    if (sheet) NewSessionSheet(app, onDismiss = { sheet = false }, onOpened = { tab ->
        sheet = false
        nav.navigate("chat/$tab") { launchSingleTop = true }
    })
}
