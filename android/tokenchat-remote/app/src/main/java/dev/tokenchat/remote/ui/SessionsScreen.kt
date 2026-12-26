package dev.tokenchat.remote.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.ui.draw.clip
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.clickable
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.IntrinsicSize
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.ExtendedFloatingActionButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.Add
import androidx.compose.material.icons.filled.AccountCircle
import androidx.compose.material.icons.filled.DateRange
import androidx.compose.material.icons.filled.Home
import androidx.compose.material.icons.filled.Clear
import androidx.compose.material.icons.filled.MoreVert
import androidx.compose.material.icons.filled.Search
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.SwipeToDismissBox
import androidx.compose.material3.SwipeToDismissBoxValue
import androidx.compose.material3.rememberSwipeToDismissBoxState
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.TopAppBarDefaults
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import androidx.compose.runtime.Composable
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import kotlinx.coroutines.launch
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.runtime.toMutableStateList
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import dev.tokenchat.remote.TokenChatApp
import dev.tokenchat.remote.data.ConnState
import dev.tokenchat.remote.data.Pending
import dev.tokenchat.remote.data.Row
import dev.tokenchat.remote.data.RowText
import dev.tokenchat.remote.data.Unread
import dev.tokenchat.remote.data.SideRow
import dev.tokenchat.remote.data.TabInfo
import dev.tokenchat.remote.data.Target
import dev.tokenchat.remote.ui.components.CardActions
import dev.tokenchat.remote.ui.components.ConnectionPill
import dev.tokenchat.remote.ui.components.PermissionCard
import dev.tokenchat.remote.ui.components.QuestionCard
import dev.tokenchat.remote.ui.components.StateGlyph
import dev.tokenchat.remote.ui.components.Stripe
import dev.tokenchat.remote.ui.theme.LocalTokenColors
import dev.tokenchat.remote.ui.theme.cssColor

fun actionsFor(app: TokenChatApp, t: Target) = object : CardActions {
    override fun permission(decision: String) { app.store.permission(t, decision) }
    override fun answer(answers: Map<String, String>) { app.store.answer(t, answers) }
    override fun decline() { app.store.decline(t) }
    override fun card(key: String) { app.store.card(t, key) }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun SessionsScreen(app: TokenChatApp, onOpen: (Int) -> Unit, onNew: () -> Unit, onSettings: () -> Unit = {}, onOrg: () -> Unit = {}, onHistory: () -> Unit = {}) {
    val c = LocalTokenColors.current
    val store = app.store
    val state by store.state.collectAsStateWithLifecycle()
    val hello by store.hello.collectAsStateWithLifecycle()
    val paired by app.paired.collectAsStateWithLifecycle()
    val tabs by store.tabs.collectAsStateWithLifecycle()
    val side by store.side.collectAsStateWithLifecycle()
    val attention by store.attention.collectAsStateWithLifecycle()
    val usage by store.usage.collectAsStateWithLifecycle()
    val seen by app.settings.reads.seen.collectAsStateWithLifecycle()
    val pending = attention.groupingBy { it.tab }.eachCount()
    LaunchedEffect(tabs) { app.settings.reads.baseline(tabs) }
    val now by produceState(System.currentTimeMillis()) { while (true) { kotlinx.coroutines.delay(30_000); value = System.currentTimeMillis() } }
    var acting by remember { mutableStateOf<TabInfo?>(null) }   // the long-pressed row's sheet
    var renaming by remember { mutableStateOf<TabInfo?>(null) }
    var closing by remember { mutableStateOf<TabInfo?>(null) }
    var switching by remember { mutableStateOf<dev.tokenchat.remote.data.Account?>(null) }   // the account the confirm asks about
    val context = LocalContext.current
    // the PC's answer to a switch (from here or the limit notification): one toast, ok or the reason
    LaunchedEffect(Unit) {
        store.events.collect { m ->
            if (m !is dev.tokenchat.remote.data.Msg.Swapped) return@collect
            val who = store.usage.value.firstOrNull { it.n == m.n }?.email ?: "account ${m.n}"
            android.widget.Toast.makeText(context, m.error?.let { "Switch failed: $it" } ?: "PC switched to $who", android.widget.Toast.LENGTH_SHORT).show()
        }
    }
    fun park(t: TabInfo) {
        val now = store.park(t.id)
        android.widget.Toast.makeText(context, if (now) "Parking ${t.title}" else "Offline: /park queued", android.widget.Toast.LENGTH_SHORT).show()
    }
    val rowActions = object : RowActions {
        override fun open(t: Int) = onOpen(t)
        override fun menu(t: TabInfo) { acting = t }
        override fun read(t: TabInfo) = app.settings.reads.markRead(t)
        override fun park(t: TabInfo) = park(t)
    }
    val list = rememberLazyListState()
    val expanded by remember { derivedStateOf { list.firstVisibleItemIndex == 0 && list.firstVisibleItemScrollOffset < 40 } }
    var menu by remember { mutableStateOf(false) }
    var searching by rememberSaveable { mutableStateOf(false) }
    var query by rememberSaveable { mutableStateOf("") }
    val manager by store.manager.collectAsStateWithLifecycle()
    var showDone by rememberSaveable { mutableStateOf(false) }
    val queueOpen = rememberSaveable(saver = androidx.compose.runtime.saveable.listSaver<MutableList<String>, String>({ it.toList() }, { it.toMutableStateList() })) {
        mutableStateListOf<String>()
    }
    val folded = rememberSaveable(saver = androidx.compose.runtime.saveable.listSaver<MutableList<String>, String>({ it.toList() }, { it.toMutableStateList() })) {
        mutableListOf<String>().toMutableStateList()
    }

    Scaffold(
        containerColor = MaterialTheme.colorScheme.background,
        topBar = {
            TopAppBar(
                colors = TopAppBarDefaults.topAppBarColors(containerColor = MaterialTheme.colorScheme.background),
                title = {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Text(hello?.name ?: paired?.name ?: "PC", fontWeight = FontWeight.SemiBold, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f, fill = false))
                        Spacer(Modifier.width(10.dp))
                        ConnectionPill(state)
                    }
                },
                actions = {
                    IconButton(onClick = { searching = !searching; if (!searching) query = "" }) {
                        Icon(Icons.Filled.Search, contentDescription = if (searching) "Close search" else "Search sessions", tint = if (searching) c.blue else c.dim)
                    }
                    Box {
                        IconButton(onClick = { menu = true }) { Icon(Icons.Filled.MoreVert, contentDescription = "More options", tint = c.dim) }
                        DropdownMenu(expanded = menu, onDismissRequest = { menu = false }) {
                            DropdownMenuItem(text = { Text("Reconnect now") }, onClick = { menu = false; app.connection.retryNow() })
                            DropdownMenuItem(text = { Text("Settings") }, onClick = { menu = false; onSettings() })
                        }
                    }
                },
            )
        },
        // the dedicated buttons: Manager is the organogram and the manager chat as one section
        bottomBar = {
            MainNavBar(Section.Sessions, { if (it == Section.Manager) onOrg() else if (it == Section.History) onHistory() }, store.manager.collectAsStateWithLifecycle().value)
        },
        floatingActionButton = {
            ExtendedFloatingActionButton(
                onClick = onNew, expanded = expanded,
                icon = { Icon(Icons.Filled.Add, contentDescription = null) }, text = { Text("New session") },
            )
        },
    ) { pad ->
      // outside the list: a lazy item growing from 0dp at index 0 stays scrolled off above the viewport
      androidx.compose.foundation.layout.Column(Modifier.padding(pad).fillMaxSize()) {
        dev.tokenchat.remote.ui.components.ConnectionHint(app, state)
        dev.tokenchat.remote.ui.components.UpdateBanner(app, state)
        val focus = remember { androidx.compose.ui.focus.FocusRequester() }
        LaunchedEffect(searching) { if (searching) runCatching { focus.requestFocus() } }
        if (searching) OutlinedTextField(
            query, { query = it }, singleLine = true, placeholder = { Text("Search title, project, last reply") },
            leadingIcon = { Icon(Icons.Filled.Search, contentDescription = null, tint = c.faint) },
            trailingIcon = { if (query.isNotEmpty()) IconButton(onClick = { query = "" }) { Icon(Icons.Filled.Clear, contentDescription = "Clear search", tint = c.faint) } },
            modifier = Modifier.padding(horizontal = 12.dp, vertical = 4.dp).fillMaxWidth().focusRequester(focus),
        )
        PullToRefreshBox(
            isRefreshing = state is ConnState.Connecting,
            onRefresh = { app.connection.retryNow() },
            modifier = Modifier.weight(1f).fillMaxWidth(),
        ) {
            LazyColumn(state = list, contentPadding = PaddingValues(bottom = 96.dp), modifier = Modifier.fillMaxSize()) {
                val s = state
                if (s is ConnState.Offline && s.unauthorized) item {
                    Banner("The PC refused this phone's token.", "Re-pair") { app.unpair() }
                }
                if (usage.isNotEmpty()) item(key = "usage") { UsageCard(usage) { switching = it } }
                if (attention.isNotEmpty()) {
                    item { SectionLabel("Needs you · ${attention.size}", c.yellow) }
                    items(attention, key = { "a" + it.aid }) { p -> NeedsYouCard(app, p, onOpen) }
                }
                val q = query.trim()
                if (searching && q.isNotEmpty()) {
                    val hits = dev.tokenchat.remote.data.SessionSearch.filter(side, tabs, q)
                    item { SectionLabel("Matches · ${hits.size}", c.faint) }
                    items(hits, key = { "q${it.tab}-${it.name}" }) { row ->
                        val t = tabs.firstOrNull { it.id == row.tab }
                        SessionRow(row, t, t != null && Unread.isUnread(t, seen), now, rowActions, pending[row.tab] ?: 0, showProject = true)
                    }
                    if (hits.isEmpty()) item { Text("Nothing matches “$q”.", color = c.faint, modifier = Modifier.padding(24.dp)) }
                } else {
                // the manager on top of the list (the organogram's top card): a tap opens the Manager section
                manager?.let { m -> item(key = "manager") { ManagerRow(m, onOrg) } }
                item(key = "sessions-label") {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Box(Modifier.weight(1f)) { SectionLabel("Sessions", c.faint) }
                        Text(if (showDone) "✓ done today" else "done today", color = if (showDone) c.dim else c.faint, fontSize = 12.sp,
                            modifier = Modifier.clickable { showDone = !showDone }.padding(start = 12.dp, end = 20.dp, top = 16.dp, bottom = 6.dp))
                    }
                }
                if (side.isNotEmpty()) {
                    var header: SideRow.Header? = null
                    // a group's board tasks go after its last row: queued ones behind the header's chip, finished ones with "done today"
                    fun flush(h: SideRow.Header?) {
                        if (h == null || h.name in folded) return
                        val rows = (if (h.name in queueOpen) h.queued else emptyList()) + (if (showDone) h.done else emptyList())
                        rows.forEach { t -> item(key = "bt${h.name}-${t.id}") { BoardTaskLine(t) } }
                    }
                    side.forEach { row ->
                        when (row) {
                            is SideRow.Header -> {
                                flush(header)
                                header = row
                                val name = row.name
                                item(key = "h$name") {
                                    GroupHeader(row, name in folded, name in queueOpen,
                                        onQueue = { if (name in queueOpen) queueOpen.remove(name) else queueOpen.add(name) }) {
                                        if (name in folded) folded.remove(name) else folded.add(name)
                                    }
                                }
                            }
                            is SideRow.Session -> {
                                val h = header?.name
                                if (h == null || h !in folded) item(key = "s${row.tab}-${row.name}-${row.depth}") {
                                    val t = tabs.firstOrNull { it.id == row.tab }
                                    SessionRow(row, t, t != null && Unread.isUnread(t, seen), now, rowActions, pending[row.tab] ?: 0)
                                }
                            }
                        }
                    }
                    flush(header)
                } else {
                    // no sidebar (an old server): this window's tabs, grouped by project
                    tabs.filterNot { it.manager }.groupBy { it.project ?: "" }.forEach { (proj, ts) ->
                        item(key = "hp$proj") { GroupHeader(SideRow.Header(proj.ifEmpty { "other" }, ts.first().color, ts.size, false, null), false) {} }
                        items(ts, key = { "t" + it.id }) { t ->
                            SessionRow(SideRow.Session(t.id, t.title, t.project, t.color, t.state, 0, false, null), t, Unread.isUnread(t, seen), now, rowActions, pending[t.id] ?: 0)
                        }
                    }
                }
                }
                if (side.isEmpty() && tabs.isEmpty()) item {
                    Text(
                        if (state is ConnState.Live) "No sessions open on the PC." else "Waiting for the PC…",
                        color = c.faint, modifier = Modifier.padding(24.dp),
                    )
                }
            }
        }
      }
    }

    acting?.let { t ->
        val live = tabs.firstOrNull { it.id == t.id } ?: t
        ModalBottomSheet(onDismissRequest = { acting = null }, containerColor = c.card) {
            Column(Modifier.padding(horizontal = 20.dp).padding(bottom = 24.dp)) {
                Text(live.title, color = c.text, fontSize = 18.sp, fontWeight = FontWeight.SemiBold)
                val sub = RowText.subtitle(live.project, RowText.ago(live.last, now)?.let { if (it == "now") "active now" else "$it ago" }, null)
                if (sub.isNotEmpty()) Text(sub, color = c.faint, fontSize = 13.sp, modifier = Modifier.padding(top = 2.dp))
                live.snippet?.let { Text(it, color = c.dim, fontSize = 14.sp, modifier = Modifier.padding(top = 8.dp)) }
                Spacer(Modifier.height(12.dp))
                SheetItem("Open") { acting = null; onOpen(live.id) }
                if (Unread.isUnread(live, seen)) SheetItem("Mark read") { acting = null; app.settings.reads.markRead(live) }
                SheetItem("Rename") { acting = null; renaming = live }
                SheetItem("Park  (/park)") { acting = null; park(live) }
                SheetItem("Close tab on the PC", c.red) { acting = null; closing = live }
            }
        }
    }

    renaming?.let { t ->
        var text by remember(t.id) { mutableStateOf(t.title) }
        AlertDialog(
            onDismissRequest = { renaming = null },
            title = { Text("Rename session") },
            text = {
                Column {
                    OutlinedTextField(text, { text = it }, singleLine = true, modifier = Modifier.fillMaxWidth())
                    Text("Shows on the PC too; it stops the automatic titles for this session.", color = c.faint, fontSize = 12.sp, modifier = Modifier.padding(top = 6.dp))
                }
            },
            confirmButton = {
                TextButton(enabled = text.isNotBlank() && store.state.value is ConnState.Live, onClick = {
                    store.rename(t.id, text.trim()); renaming = null
                }) { Text("Rename") }
            },
            dismissButton = { TextButton(onClick = { renaming = null }) { Text("Cancel") } },
        )
    }

    closing?.let { t ->
        AlertDialog(
            onDismissRequest = { closing = null },
            title = { Text("Close this tab?") },
            text = { Text("\u201c${t.title}\u201d closes on the PC and its claude process ends. Park it first to resume it later.") },
            confirmButton = {
                TextButton(enabled = store.state.value is ConnState.Live, onClick = { store.close(t.id); closing = null }) { Text("Close", color = c.red) }
            },
            dismissButton = { TextButton(onClick = { closing = null }) { Text("Cancel") } },
        )
    }

    switching?.let { a ->
        AlertDialog(
            onDismissRequest = { switching = null },
            title = { Text("Switch the PC's account?") },
            text = {
                Text("Switch to ${a.email ?: "account ${a.n}"} (5h ${a.five.pct}, 7d ${a.seven.pct}). " +
                    "The cache is per account: every warm window rewrites its conversation at 2x on the next turn. Park big ones first.")
            },
            confirmButton = {
                TextButton(enabled = store.state.value is ConnState.Live, onClick = { store.swap(a.n); switching = null }) { Text("Switch") }
            },
            dismissButton = { TextButton(onClick = { switching = null }) { Text("Cancel") } },
        )
    }
}

private interface RowActions {
    fun open(t: Int)
    fun menu(t: TabInfo)
    fun read(t: TabInfo)
    fun park(t: TabInfo)
}

@Composable
private fun SheetItem(label: String, color: androidx.compose.ui.graphics.Color = LocalTokenColors.current.text, onClick: () -> Unit) =
    Text(label, color = color, fontSize = 16.sp, modifier = Modifier.fillMaxWidth().clickable(onClick = onClick).padding(vertical = 14.dp))

@Composable
private fun SectionLabel(text: String, color: androidx.compose.ui.graphics.Color) =
    Text(text.uppercase(), color = color, fontSize = 12.sp, fontWeight = FontWeight.SemiBold, letterSpacing = 0.8.sp,
        modifier = Modifier.padding(start = 20.dp, top = 16.dp, bottom = 6.dp))

@Composable
private fun Banner(text: String, action: String, onAction: () -> Unit) {
    val c = LocalTokenColors.current
    Row(Modifier.padding(12.dp).fillMaxWidth().background(c.red.copy(alpha = 0.14f), RoundedCornerShape(12.dp)).padding(horizontal = 14.dp, vertical = 6.dp), verticalAlignment = Alignment.CenterVertically) {
        Text(text, color = c.text, modifier = Modifier.weight(1f))
        TextButton(onClick = onAction) { Text(action, color = c.red) }
    }
}

@Composable
private fun NeedsYouCard(app: TokenChatApp, p: Pending, onOpen: (Int) -> Unit) {
    val c = LocalTokenColors.current
    val a = actionsFor(app, Target.ByAid(p.aid))
    Column(Modifier.padding(horizontal = 12.dp, vertical = 5.dp)) {
        Row(
            Modifier.fillMaxWidth().clickable(enabled = p.tab != null) { p.tab?.let(onOpen) }.padding(horizontal = 4.dp, vertical = 4.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            Stripe(cssColor(p.color, c.faint), Modifier.height(14.dp))
            Spacer(Modifier.width(8.dp))
            Text(p.title ?: "session", color = c.dim, fontSize = 13.sp, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f))
            p.project?.let { Text(it, color = c.faint, fontSize = 12.sp) }
            if (p.tab != null) Text("  open ›", color = c.blue, fontSize = 12.sp)
        }
        when (val r = p.row) {
            is Row.Permission -> PermissionCard(r, a, compact = true)
            is Row.QuestionRow -> QuestionCard(r, a)
            else -> Unit
        }
    }
}

@Composable
private fun GroupHeader(h: SideRow.Header, folded: Boolean, queueOpen: Boolean = false, onQueue: () -> Unit = {}, onToggle: () -> Unit) {
    val c = LocalTokenColors.current
    Row(Modifier.fillMaxWidth().clickable(onClick = onToggle).padding(horizontal = 20.dp, vertical = 10.dp), verticalAlignment = Alignment.CenterVertically) {
        Text(if (folded) "▸" else "▾", color = c.faint, modifier = Modifier.width(16.dp))
        Stripe(cssColor(h.color, c.faint), Modifier.height(14.dp))
        Spacer(Modifier.width(8.dp))
        Text(h.name, color = c.dim, fontWeight = FontWeight.SemiBold, fontSize = 14.sp, modifier = Modifier.weight(1f))
        // the project's queued board tasks: a tap lists them after the group's last row
        if (h.queued.isNotEmpty()) Text("${if (queueOpen) "▾" else "▸"} ${h.queued.size} queued", color = c.dim, fontSize = 12.sp,
            modifier = Modifier.clip(RoundedCornerShape(50)).background(c.track).clickable(onClick = onQueue)
                .padding(horizontal = 8.dp, vertical = 2.dp))
        if (h.count > 0) Text("  ${h.count}", color = c.faint, fontSize = 12.sp)
    }
}

/** The manager pinned on top of Sessions: state dot, title, context and cache; yellow while it needs you. */
@Composable
private fun ManagerRow(m: dev.tokenchat.remote.data.ManagerInfo, onOpen: () -> Unit) {
    val c = LocalTokenColors.current
    val tone = if (m.needs) c.yellow else when (m.state) { "working" -> c.blue; "exited" -> c.faint; else -> c.green }
    Row(Modifier.fillMaxWidth().clickable(onClick = onOpen).background(if (m.needs) c.yellow.copy(alpha = .12f) else androidx.compose.ui.graphics.Color.Transparent)
        .padding(horizontal = 20.dp, vertical = 12.dp), verticalAlignment = Alignment.CenterVertically) {
        Box(Modifier.size(9.dp).background(tone, RoundedCornerShape(50)))
        Spacer(Modifier.width(12.dp))
        Text("Manager", color = c.text, fontSize = 16.sp, fontWeight = FontWeight.SemiBold)
        Text(if (m.needs) "  needs you" else "  ${m.state}", color = if (m.needs) c.yellow else c.faint, fontSize = 13.sp, modifier = Modifier.weight(1f))
        if (m.badge.isNotEmpty()) Text(m.badge, color = c.faint, fontSize = 12.sp)
    }
}

/** A board task under its project's rows: a dot coloured by state and the title; struck through once finished today. */
@Composable
private fun BoardTaskLine(t: dev.tokenchat.remote.data.TaskBrief) {
    val c = LocalTokenColors.current
    val done = t.state == "completed"
    val tone = when (t.state) { "plan_review" -> c.orange; "ready" -> c.green; "completed" -> c.blue; else -> c.faint }
    Row(Modifier.fillMaxWidth().padding(start = 48.dp, end = 20.dp, top = 3.dp, bottom = 3.dp), verticalAlignment = Alignment.CenterVertically) {
        Box(Modifier.size(6.dp).background(tone, RoundedCornerShape(50)))
        Spacer(Modifier.width(8.dp))
        Text(t.title, color = if (done) c.faint else c.dim, fontSize = 13.sp, maxLines = 1, overflow = TextOverflow.Ellipsis,
            textDecoration = if (done) androidx.compose.ui.text.style.TextDecoration.LineThrough else null)
    }
}

/** A session row: title (one line, the sheet shows it whole), then project · last activity · snippet, then the widget's
 *  figures. Rows of this window's tabs swipe (right: mark read, left: park) and long-press to the actions sheet. */
@OptIn(ExperimentalFoundationApi::class, ExperimentalMaterial3Api::class)
@Composable
private fun SessionRow(s: SideRow.Session, tab: TabInfo?, unread: Boolean, now: Long, act: RowActions, pending: Int = 0, showProject: Boolean = false) {
    val c = LocalTokenColors.current
    val openable = s.tab != null
    val body: @Composable () -> Unit = {
        Row(
            Modifier.fillMaxWidth().height(IntrinsicSize.Min).background(MaterialTheme.colorScheme.background)
                .background(if (s.exit) c.red.copy(alpha = .12f) else androidx.compose.ui.graphics.Color.Transparent)
                .combinedClickable(enabled = openable, onClick = { s.tab?.let(act::open) }, onLongClick = tab?.let { { act.menu(it) } })
                .padding(start = (12 + s.depth * 16).dp, end = 16.dp).alpha(if (openable) 1f else 0.55f),
        ) {
            Stripe(cssColor(s.color, c.faint), Modifier.fillMaxHeight().padding(vertical = 6.dp))
            Column(Modifier.weight(1f).padding(start = 12.dp, top = 10.dp, bottom = 10.dp)) {
                Row(verticalAlignment = Alignment.CenterVertically) {
                    StateGlyph(tab?.state ?: s.state, pending > 0 || tab?.waiting == true || s.state == "waiting", s.row?.cold == true)
                    Spacer(Modifier.width(10.dp))
                    Text(s.name.ifEmpty { tab?.title ?: "session" }, color = c.text, fontSize = 16.sp,
                        fontWeight = if (unread || pending > 0) FontWeight.SemiBold else FontWeight.Normal,
                        maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f))
                    if (unread) Box(Modifier.padding(start = 6.dp).size(8.dp).background(c.blue, RoundedCornerShape(50)))
                    RowText.ago(tab?.last, now)?.let { Text("  $it", color = if (unread) c.dim else c.faint, fontSize = 12.sp) }
                }
                val (kind, line) = RowText.status(tab?.state ?: s.state, tab?.waiting == true || s.state == "waiting", pending, tab?.step, tab?.snippet)
                val sub = listOfNotNull((s.project ?: tab?.project)?.takeIf { showProject }, line?.takeIf { it.isNotBlank() }).joinToString(" · ")
                if (sub.isNotEmpty()) Text(sub, color = dev.tokenchat.remote.ui.components.statusColor(kind, if (unread) c.dim else c.faint),
                    fontSize = 13.sp, maxLines = if (kind == RowText.Kind.Idle && unread) 2 else 1, overflow = TextOverflow.Ellipsis,
                    fontWeight = if (kind == RowText.Kind.Needs) FontWeight.SemiBold else FontWeight.Normal,
                    modifier = Modifier.padding(start = 20.dp, top = 3.dp))
                // tab health first (tab_health.py via tabs.json), then the task line; cold+blocked adds "/exit this tab"
                if (s.healthLabel != null || s.task != null) Row(Modifier.padding(start = 20.dp, top = 3.dp), verticalAlignment = Alignment.CenterVertically) {
                    s.healthLabel?.let {
                        val hc = when (s.health) { "warm" -> c.green; "cold (small)" -> c.dim; "cold" -> c.orange; "blocked", "cold+blocked" -> c.red; else -> c.faint }
                        Text(it, color = hc, fontSize = 11.sp, maxLines = 1,
                            modifier = Modifier.border(1.dp, hc, RoundedCornerShape(4.dp)).padding(horizontal = 5.dp))
                        Spacer(Modifier.width(6.dp))
                    }
                    s.task?.let { Text(it, color = c.dim, fontSize = 12.sp, maxLines = 1, overflow = TextOverflow.Ellipsis) }
                }
                if (s.exit) Text("/exit this tab", color = c.red, fontSize = 12.sp, fontWeight = FontWeight.SemiBold,
                    modifier = Modifier.padding(start = 20.dp, top = 2.dp))
                s.needs?.let { Text("needs you: $it", color = c.yellow, fontSize = 12.sp, fontWeight = FontWeight.SemiBold, maxLines = 2,
                    overflow = TextOverflow.Ellipsis, modifier = Modifier.padding(start = 20.dp, top = 2.dp)) }
                dev.tokenchat.remote.ui.components.FigureLine(s.row, s.master, s.delegate, Modifier.padding(start = 20.dp, top = 5.dp))
            }
        }
    }
    if (tab == null) { body(); return }
    val swipe = rememberSwipeToDismissBoxState()
    val scope = androidx.compose.runtime.rememberCoroutineScope()
    SwipeToDismissBox(
        state = swipe,
        backgroundContent = {
            val right = swipe.dismissDirection == SwipeToDismissBoxValue.StartToEnd
            Box(
                Modifier.fillMaxSize().background(if (right) c.blue.copy(alpha = 0.25f) else c.yellow.copy(alpha = 0.25f)).padding(horizontal = 24.dp),
                contentAlignment = if (right) Alignment.CenterStart else Alignment.CenterEnd,
            ) { Text(if (right) "Mark read" else "Park", color = c.text, fontWeight = FontWeight.SemiBold) }
        },
        onDismiss = { v ->
            if (v == SwipeToDismissBoxValue.StartToEnd) act.read(tab) else if (v == SwipeToDismissBoxValue.EndToStart) act.park(tab)
            scope.launch { swipe.reset() }   // the row stays: both are actions, not removals
        },
    ) { body() }
}

/** Plan limits per account, as the PC's sidebar header: 5h and 7d bars with % and time to reset. Others fold under the active one. */
@Composable
private fun UsageCard(accounts: List<dev.tokenchat.remote.data.Account>, onSwitch: (dev.tokenchat.remote.data.Account) -> Unit) {
    val c = LocalTokenColors.current
    var open by androidx.compose.runtime.saveable.rememberSaveable { mutableStateOf(false) }
    val shown = if (open) accounts else accounts.take(1)
    Column(
        Modifier.fillMaxWidth().padding(horizontal = 12.dp, vertical = 6.dp).background(c.card, RoundedCornerShape(14.dp))
            .clickable(enabled = accounts.size > 1) { open = !open }.padding(horizontal = 14.dp, vertical = 10.dp),
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        shown.forEach { a ->
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(
                    (if (a.active) "● " else "○ ") + (a.email ?: "account ${a.n}"),
                    fontSize = 12.sp, color = if (a.active) c.text else c.faint, maxLines = 1,
                    overflow = androidx.compose.ui.text.style.TextOverflow.Ellipsis, modifier = Modifier.weight(1f),
                )
                if (!a.active) Text(
                    "Switch", fontSize = 12.sp, color = c.blue,
                    modifier = Modifier.clickable { onSwitch(a) }.padding(horizontal = 8.dp, vertical = 2.dp),
                )
                if (a === accounts.first() && accounts.size > 1) Text(if (open) "▴" else "+${accounts.size - 1} ▾", fontSize = 11.sp, color = c.faint)
            }
            UsageGauge("5h", a.five)
            UsageGauge("7d", a.seven)
        }
    }
}

@Composable
private fun UsageGauge(label: String, g: dev.tokenchat.remote.data.Gauge) {
    val c = LocalTokenColors.current
    Row(verticalAlignment = Alignment.CenterVertically) {
        Text(label, fontSize = 11.sp, color = c.faint, modifier = Modifier.width(22.dp))
        Box(Modifier.weight(1f).height(6.dp).background(c.track, RoundedCornerShape(50))) {
            Box(Modifier.fillMaxWidth(g.fill.toFloat().coerceIn(0f, 1f)).height(6.dp).background(cssColor(g.color, c.green), RoundedCornerShape(50)))
        }
        Text(g.pct, fontSize = 12.sp, color = c.text, modifier = Modifier.padding(start = 8.dp).width(38.dp), textAlign = androidx.compose.ui.text.style.TextAlign.End)
        Text(g.resetsIn, fontSize = 11.sp, color = c.faint, modifier = Modifier.padding(start = 6.dp).width(52.dp))
    }
}
