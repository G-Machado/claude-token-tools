package dev.tokenchat.remote.ui

import androidx.activity.compose.BackHandler
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.core.tween
import androidx.compose.animation.slideInHorizontally
import androidx.compose.animation.slideOutHorizontally
import androidx.compose.foundation.background
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.material.icons.filled.AccountCircle
import androidx.compose.material.icons.filled.Email
import androidx.compose.material.icons.filled.List
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.IntrinsicSize
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.consumeWindowInsets
import androidx.compose.foundation.layout.ime
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.automirrored.filled.ArrowForward
import androidx.compose.material.icons.filled.Check
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.TextButton
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Text
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.TopAppBarDefaults
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import dev.tokenchat.remote.TokenChatApp
import dev.tokenchat.remote.data.OrgNode
import dev.tokenchat.remote.ui.components.Stripe
import dev.tokenchat.remote.ui.theme.LocalTokenColors
import dev.tokenchat.remote.ui.theme.TokenColors

/** The Manager section's board task table (the organogram moved into the Sessions rows); was: the desktop organogram as a list (a phone has no width for its columns): the manager, each open project with its
 *  sessions, then the parked-only projects. A tab card opens its tab; the server pushes changes. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun OrgScreen(app: TokenChatApp, onBack: () -> Unit, onOpen: (Int) -> Unit, subscribe: Boolean = true,
    bottomBar: @Composable () -> Unit = {}) {
    val c = LocalTokenColors.current
    val store = app.store
    val org by store.org.collectAsStateWithLifecycle()
    if (subscribe) DisposableEffect(Unit) {
        store.openOrg()
        onDispose { store.closeOrg() }
    }

    Scaffold(
        containerColor = MaterialTheme.colorScheme.background,
        bottomBar = bottomBar,
        topBar = {
            TopAppBar(
                colors = TopAppBarDefaults.topAppBarColors(containerColor = MaterialTheme.colorScheme.background),
                navigationIcon = { IconButton(onClick = onBack) { Icon(Icons.AutoMirrored.Filled.ArrowBack, contentDescription = "Back", tint = c.dim) } },
                title = {
                    Column {
                        Text("Manager", fontSize = 18.sp, fontWeight = FontWeight.SemiBold)
                        org?.let { o -> CountPills(o, c) }
                    }
                },
            )
        },
    ) { pad ->
        if (org == null) {
            LoadingCards(c, Modifier.padding(pad).fillMaxSize())
            return@Scaffold
        }
        TaskList(org!!, Modifier.padding(pad).fillMaxSize())
    }
}

/** The one Manager section: the manager's chat full screen, its "Tasks" header button opening the board's task list
 *  as a near-full-height sheet (caret rows; Back or a swipe down closes it). The section bar stays under the chat,
 *  stepping aside while typing. With no manager tab open it is the task list alone. The org feed is held open here. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun ManagerScreen(app: TokenChatApp, onBack: () -> Unit, onOpen: (Int) -> Unit, onSection: (Section) -> Unit = {}) {
    val c = LocalTokenColors.current
    val store = app.store
    val org by store.org.collectAsStateWithLifecycle()
    DisposableEffect(Unit) {
        store.openOrg()
        onDispose { store.closeOrg() }
    }
    val tab = org?.manager?.tab
    var tasks by rememberSaveable { mutableStateOf(false) }
    val imeOpen = WindowInsets.ime.getBottom(LocalDensity.current) > 0
    Scaffold(
        containerColor = MaterialTheme.colorScheme.background,
        bottomBar = { if (!imeOpen) MainNavBar(Section.Manager, onSection, store.manager.collectAsStateWithLifecycle().value) },
    ) { pad ->
        // inner screens get the space above the bar; consuming the padding keeps their own insets from doubling it
        Box(Modifier.padding(pad).consumeWindowInsets(pad).fillMaxSize()) {
            if (tab == null) OrgScreen(app, onBack, onOpen, subscribe = false)
            else ChatScreen(app, tab, onBack = onBack, title = "Manager", actions = {
                val o = org
                val yours = o?.tasks?.count { it.needs.isNotEmpty() } ?: 0
                TextButton(onClick = { tasks = !tasks }) {
                    Icon(Icons.Filled.List, contentDescription = null, tint = if (yours > 0) c.yellow else c.dim, modifier = Modifier.size(18.dp))
                    Spacer(Modifier.width(4.dp))
                    Text(if (yours > 0) "Tasks · $yours" else "Tasks", color = if (yours > 0) c.yellow else c.dim, fontSize = 13.sp)
                }
            })
        }
    }
    val o = org
    if (tasks && tab != null && o != null) {
        ModalBottomSheet(onDismissRequest = { tasks = false }, sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true),
            containerColor = MaterialTheme.colorScheme.background) {
            TaskList(o, Modifier.fillMaxWidth().fillMaxHeight(.92f))
        }
    }
}

/** Running / waiting / parked counts as pills coloured like the card dots (the desktop legend's style). */
@Composable
private fun CountPills(org: dev.tokenchat.remote.data.Msg.Org, c: TokenColors) {
    val all = mutableListOf<OrgNode>()
    fun walk(n: OrgNode) { all += n; n.children.forEach(::walk) }
    org.manager?.let(::walk); org.projects.forEach(::walk)
    val sessions = all.filter { it.kind == "session" || it.kind == "manager" }
    val counts = listOf(
        Triple("running", sessions.count { it.status == "running" }, c.green),
        Triple("waiting", sessions.count { it.status == "waiting" || it.status == "asking" }, c.yellow),
        Triple("parked", all.count { it.kind == "parked" }, c.faint),
    ).filter { it.second > 0 }
    if (counts.isEmpty()) { if (org.header.isNotEmpty()) Text(org.header, fontSize = 12.sp, color = c.dim); return }
    Row(horizontalArrangement = Arrangement.spacedBy(6.dp), modifier = Modifier.padding(top = 2.dp)) {
        counts.forEach { (label, n, col) ->
            Row(Modifier.background(col.copy(alpha = .14f), RoundedCornerShape(50)).padding(horizontal = 8.dp, vertical = 1.dp),
                verticalAlignment = Alignment.CenterVertically) {
                Box(Modifier.size(6.dp).background(col, CircleShape)); Spacer(Modifier.width(5.dp))
                Text("$n $label", fontSize = 11.sp, color = c.dim, style = Tnum)
            }
        }
    }
}

/** Tabular figures: counts, context and cost keep their width as they tick. */
private val Tnum = androidx.compose.ui.text.TextStyle(fontFeatureSettings = "tnum")

/** Three pulsing placeholder cards while the first org snapshot is on its way. */
@Composable
private fun LoadingCards(c: TokenColors, modifier: Modifier) {
    val a by rememberInfiniteTransition(label = "shimmer").animateFloat(.35f, .8f,
        infiniteRepeatable(androidx.compose.animation.core.tween(800, easing = LinearEasing), RepeatMode.Reverse), label = "shimmer")
    Column(modifier.padding(12.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
        listOf(1f, .85f, .7f).forEachIndexed { i, w ->
            Box(Modifier.padding(start = (i * 14).dp).fillMaxWidth(w).height(52.dp).alpha(a).background(c.track, RoundedCornerShape(12.dp)))
        }
    }
}

/** Cards depth-first: the manager, each open project with its sessions, then the parked-only projects as pills. Tree
 *  rails join a card to its parent; a session card's tap shows its queued tasks; its open button opens the tab. */
/** One task table row, two lines for a phone: status and title, then project · owner · age, blockers, what it needs.
 *  With a brief, plan or summary, a caret at the right of line 1; a tap on the row shows them as labelled text below. */
@Composable
private fun BoardTaskRow(t: dev.tokenchat.remote.data.BoardRow, c: TokenColors, open: Boolean, onToggle: () -> Unit, modifier: Modifier) {
    val done = t.state == "completed"
    val tone = stateTone(c, t.state)
    val has = t.brief.isNotEmpty() || t.plan.isNotEmpty() || t.summary.isNotEmpty()
    Column(modifier.fillMaxWidth().then(if (has) Modifier.clickable(onClick = onToggle) else Modifier).padding(horizontal = 4.dp, vertical = 3.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(when (t.state) { "plan_review" -> "plan review"; "in_progress" -> "in progress"; "completed" -> "done"; else -> t.state },
                fontSize = 11.sp, color = tone, fontWeight = FontWeight.SemiBold,
                modifier = Modifier.background(tone.copy(alpha = .14f), RoundedCornerShape(6.dp)).padding(horizontal = 6.dp, vertical = 1.dp))
            Spacer(Modifier.width(8.dp))
            Text(t.title, fontSize = 13.sp, color = if (done) c.faint else c.text, maxLines = 1, overflow = TextOverflow.Ellipsis,
                modifier = Modifier.weight(1f))
            if (has) Text(if (open) "▾" else "▸", fontSize = 14.sp, color = c.dim, modifier = Modifier.padding(start = 8.dp, end = 4.dp))
        }
        val meta = listOf(t.project, t.owner, t.age).filter { it.isNotEmpty() }.joinToString(" · ")
        Row {
            Text(meta, fontSize = 11.sp, color = c.faint, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f, fill = false))
            if (t.blockedBy.isNotEmpty()) Text("  after ${t.blockedBy}", fontSize = 11.sp, color = c.orange, maxLines = 1, overflow = TextOverflow.Ellipsis)
            if (t.needs.isNotEmpty()) Text("  ${t.needs}", fontSize = 11.sp, color = c.yellow, fontWeight = FontWeight.SemiBold, maxLines = 1)
        }
        if (open) Column(Modifier.padding(top = 6.dp, bottom = 4.dp)) {
            listOf("Brief" to t.brief, "Plan" to t.plan, "Summary" to t.summary).filter { it.second.isNotEmpty() }.forEach { (head, text) ->
                Text(head, fontSize = 11.sp, fontWeight = FontWeight.SemiBold, color = c.faint, modifier = Modifier.padding(top = 4.dp))
                androidx.compose.foundation.text.selection.SelectionContainer {
                    Text(text, fontSize = 12.sp, color = c.text, lineHeight = 16.sp)
                }
            }
        }
    }
}

private fun stateTone(c: TokenColors, state: String): Color = when (state) {
    "plan_review" -> c.yellow; "in_progress" -> c.blue; "ready" -> c.green; "blocked" -> c.orange; else -> c.faint
}

/** The sheet's status filter, in board order. */
private val FilterStates = listOf("in_progress" to "in progress", "plan_review" to "plan review", "ready" to "ready",
    "blocked" to "blocked", "completed" to "done")

/** States shown: open work by default; held for the app process, so the choice survives the sheet closing. */
private val ShownStates = mutableStateOf(setOf("in_progress", "plan_review", "ready"))

private fun dotOf(c: TokenColors, status: String): Color = when (status) {
    "running" -> c.green; "waiting" -> c.yellow; "asking" -> c.orange; "done" -> c.blue; "exited" -> c.ghost; else -> c.faint
}

/** The board's tasks, one two-line row each: open tasks of every project, today's finished ones. */
@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun TaskList(org: dev.tokenchat.remote.data.Msg.Org, modifier: Modifier) {
    val c = LocalTokenColors.current
    if (org.tasks.isEmpty()) {
        Column(modifier.padding(32.dp), verticalArrangement = Arrangement.Center, horizontalAlignment = Alignment.CenterHorizontally) {
            Text("No board tasks", fontSize = 15.sp, color = c.dim)
            Spacer(Modifier.height(4.dp))
            Text("Nothing open or finished today. The tabs and their tasks are on Sessions.", fontSize = 12.sp, color = c.faint, textAlign = TextAlign.Center)
        }
        return
    }
    // carets survive a push and a rotation; ids gone from the board just stop matching
    var expanded by rememberSaveable { mutableStateOf(setOf<String>()) }
    val open = org.tasks.count { it.state != "completed" }
    val yours = org.tasks.count { it.needs.isNotEmpty() }
    var shown by ShownStates
    val rows = org.tasks.filter { it.state in shown }
    LazyColumn(modifier, contentPadding = PaddingValues(start = 12.dp, top = 12.dp, end = 12.dp, bottom = 96.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
        item(key = "tasks-head") {
            Text("Tasks · $open open · ${org.tasks.size - open} done today" + (if (yours > 0) " · $yours need you" else ""),
                fontSize = 12.sp, fontWeight = FontWeight.SemiBold, color = c.faint, modifier = Modifier.padding(start = 4.dp, bottom = 2.dp))
        }
        item(key = "tasks-filter") {
            FlowRow(Modifier.padding(start = 4.dp, bottom = 6.dp), horizontalArrangement = Arrangement.spacedBy(6.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                FilterStates.forEach { (state, label) ->
                    val on = state in shown
                    val tone = if (state == "completed") c.dim else stateTone(c, state)
                    val n = org.tasks.count { it.state == state }
                    Text("$label $n", fontSize = 12.sp, color = if (on) tone else c.faint, style = Tnum,
                        modifier = Modifier.clip(RoundedCornerShape(50))
                            .background(if (on) tone.copy(alpha = .16f) else Color.Transparent)
                            .border(1.dp, if (on) tone.copy(alpha = .5f) else c.track, RoundedCornerShape(50))
                            .clickable { shown = if (on) shown - state else shown + state }
                            .padding(horizontal = 10.dp, vertical = 4.dp))
                }
            }
        }
        if (rows.isEmpty()) item(key = "tasks-none") {
            Text("No tasks in the shown states", fontSize = 12.sp, color = c.faint, modifier = Modifier.padding(start = 4.dp, top = 8.dp))
        }
        rows.forEach { t ->
            item(key = "task:" + t.id) {
                BoardTaskRow(t, c, t.id in expanded, { expanded = if (t.id in expanded) expanded - t.id else expanded + t.id }, Modifier.animateItem())
            }
        }
    }
}
