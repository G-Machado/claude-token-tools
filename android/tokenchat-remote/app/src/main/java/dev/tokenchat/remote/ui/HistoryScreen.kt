package dev.tokenchat.remote.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.filled.Clear
import androidx.compose.material.icons.filled.Search
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Text
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.TopAppBarDefaults
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import dev.tokenchat.remote.TokenChatApp
import dev.tokenchat.remote.data.ConnState
import dev.tokenchat.remote.data.Msg
import dev.tokenchat.remote.data.PastItem
import dev.tokenchat.remote.data.RowText
import dev.tokenchat.remote.ui.theme.LocalTokenColors
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.withTimeoutOrNull

/** What the list shows while it has no rows: asking, or a PC whose TokenChat predates the `history` op. */
private enum class HistoryWait { Asking, Outdated, Done }

/** The desktop History page: every past session transcript on the PC, newest first, filtered by title, project or
 *  session id. A tap opens it on the PC (its tab, else a read-only one) and jumps to that chat. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun HistoryScreen(app: TokenChatApp, onBack: () -> Unit, onOpen: (Int) -> Unit, onSection: (Section) -> Unit = {}) {
    val c = LocalTokenColors.current
    val store = app.store
    val history by store.history.collectAsStateWithLifecycle()
    val state by app.connection.state.collectAsStateWithLifecycle()
    val live = state is ConnState.Live
    var wait by remember { mutableStateOf(HistoryWait.Asking) }
    var query by remember { mutableStateOf("") }
    var opening by remember { mutableStateOf<String?>(null) }
    val ctx = LocalContext.current

    // ask on every (re)connect; an older PC drops the op silently, so no answer in 5 s means it cannot list
    LaunchedEffect(live) {
        if (!live) return@LaunchedEffect
        wait = HistoryWait.Asking
        store.requestHistory()
        val got = withTimeoutOrNull(5_000) { store.events.first { it is Msg.History } }
        wait = if (got != null) HistoryWait.Done else HistoryWait.Outdated
    }
    LaunchedEffect(Unit) {
        store.events.collect { e ->
            when {
                e is Msg.Opened && opening != null -> { opening = null; onOpen(e.tab) }
                e is Msg.Error && e.aid == null && opening != null -> {
                    opening = null
                    android.widget.Toast.makeText(ctx, e.text, android.widget.Toast.LENGTH_SHORT).show()
                }
            }
        }
    }
    val rows = remember(history, query) { history?.items.orEmpty().filter { it.matches(query) } }
    val now = remember(history) { System.currentTimeMillis() }

    Scaffold(
        containerColor = MaterialTheme.colorScheme.background,
        bottomBar = { MainNavBar(Section.History, onSection, store.manager.collectAsStateWithLifecycle().value) },
        topBar = {
            TopAppBar(
                colors = TopAppBarDefaults.topAppBarColors(containerColor = MaterialTheme.colorScheme.background),
                navigationIcon = { IconButton(onClick = onBack) { Icon(Icons.AutoMirrored.Filled.ArrowBack, contentDescription = "Back", tint = c.dim) } },
                title = {
                    Column {
                        Text("History", fontSize = 18.sp, fontWeight = FontWeight.SemiBold)
                        history?.let { h ->
                            val shown = if (h.total > h.items.size) "newest ${h.items.size} of ${h.total}" else "${h.total}"
                            Text("$shown past sessions · open read-only", fontSize = 12.sp, color = c.dim)
                        }
                    }
                },
            )
        },
    ) { pad ->
        Column(Modifier.padding(pad).fillMaxSize()) {
            dev.tokenchat.remote.ui.components.ConnectionHint(app, state)
            if (history == null) {
                val text = when {
                    !live -> "Waiting for the PC…"
                    wait == HistoryWait.Outdated -> "Update TokenChat on the PC\nIts version cannot list past sessions yet."
                    else -> "Reading transcripts on the PC…"
                }
                Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) {
                    Text(text, color = if (wait == HistoryWait.Outdated && live) c.text else c.faint, textAlign = TextAlign.Center)
                }
                return@Column
            }
            OutlinedTextField(
                query, { query = it }, singleLine = true, placeholder = { Text("Filter title, project, session id") },
                leadingIcon = { Icon(Icons.Filled.Search, contentDescription = null, tint = c.faint) },
                trailingIcon = { if (query.isNotEmpty()) IconButton(onClick = { query = "" }) { Icon(Icons.Filled.Clear, contentDescription = "Clear filter", tint = c.faint) } },
                modifier = Modifier.padding(horizontal = 12.dp, vertical = 4.dp).fillMaxWidth(),
            )
            if (rows.isEmpty()) {
                Box(Modifier.fillMaxSize(), contentAlignment = Alignment.Center) { Text("No matching sessions", color = c.faint) }
                return@Column
            }
            LazyColumn(Modifier.fillMaxSize(), contentPadding = PaddingValues(12.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                items(rows, key = { it.sid }) { p ->
                    PastRow(p, now, busy = opening == p.sid, enabled = live && opening == null) {
                        opening = p.sid
                        store.openPast(p.sid)
                    }
                }
            }
        }
    }
}

@Composable
private fun PastRow(p: PastItem, now: Long, busy: Boolean, enabled: Boolean, onClick: () -> Unit) {
    val c = LocalTokenColors.current
    val sub = listOfNotNull(
        p.project.takeIf { it.isNotEmpty() },
        RowText.ago(p.`when`, now),
        if (p.cycles > 0) "${p.cycles} cycle${if (p.cycles == 1) "" else "s"}" else null,
        if (p.cost >= 0.01) "$" + String.format(java.util.Locale.US, "%.2f", p.cost) else null,
    ).joinToString(" · ")
    Column(
        Modifier.fillMaxWidth().background(c.card, RoundedCornerShape(10.dp))
            .clickable(enabled = enabled, onClick = onClick).padding(horizontal = 14.dp, vertical = 10.dp),
    ) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(p.title, fontSize = 15.sp, fontWeight = FontWeight.SemiBold, color = c.text, maxLines = 1,
                overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f))
            when {
                busy -> Text("opening…", fontSize = 12.sp, color = c.faint, modifier = Modifier.padding(start = 8.dp))
                p.open -> Text("open", fontSize = 12.sp, color = c.green, modifier = Modifier.padding(start = 8.dp))
            }
        }
        if (sub.isNotEmpty()) Text(sub, fontSize = 12.sp, color = c.dim, maxLines = 1, overflow = TextOverflow.Ellipsis)
    }
}
