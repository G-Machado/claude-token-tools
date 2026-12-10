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
import androidx.compose.material3.ExtendedFloatingActionButton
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

/** One line of the list: a card and how far it is indented. */
private data class OrgLine(val node: OrgNode, val indent: Int)

/** Depth-first, as the desktop's columns read top to bottom: a project's sessions, delegates, parked strands, comments. */
private fun flatten(n: OrgNode, indent: Int, out: MutableList<OrgLine>) {
    out += OrgLine(n, indent)
    n.children.forEach { flatten(it, it.depth + 1, out) }
}

/** The desktop organogram as a list (a phone has no width for its columns): the manager, each open project with its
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
        OrgList(app, org!!, onOpen, Modifier.padding(pad).fillMaxSize())
    }
}

/** The one Manager section: the organogram full screen, and the manager's chat sliding in over it from the right on
 *  the "Manager chat" button (Back slides it out). The section bar stays under both, stepping aside while typing.
 *  With no manager tab open it is the organogram alone. The org feed is held open here for both. */
@Composable
fun ManagerScreen(app: TokenChatApp, onBack: () -> Unit, onOpen: (Int) -> Unit, onSection: (Section) -> Unit = {}) {
    val c = LocalTokenColors.current
    val store = app.store
    val org by store.org.collectAsStateWithLifecycle()
    DisposableEffect(Unit) {
        store.openOrg()
        onDispose { store.closeOrg() }
    }
    val manager = org?.manager
    val tab = manager?.tab
    var chat by rememberSaveable { mutableStateOf(false) }
    val open = chat && tab != null
    BackHandler(open) { chat = false }
    val imeOpen = WindowInsets.ime.getBottom(LocalDensity.current) > 0
    Scaffold(
        containerColor = MaterialTheme.colorScheme.background,
        bottomBar = { if (!imeOpen) MainNavBar(Section.Manager, onSection, store.manager.collectAsStateWithLifecycle().value) },
    ) { pad ->
        // inner screens get the space above the bar; consuming the padding keeps their own insets from doubling it
        Box(Modifier.padding(pad).consumeWindowInsets(pad).fillMaxSize()) {
            OrgScreen(app, onBack, onOpen, subscribe = false)
            if (tab != null && !open) {
                ExtendedFloatingActionButton(
                    onClick = { chat = true },
                    containerColor = c.card,
                    icon = { Box(Modifier.size(10.dp).background(dotOf(c, manager.status), CircleShape)) },
                    text = { Text("Manager chat") },
                    modifier = Modifier.align(Alignment.BottomEnd).padding(16.dp),
                )
            }
            AnimatedVisibility(open, Modifier.fillMaxSize(),
                enter = slideInHorizontally(tween(250)) { it }, exit = slideOutHorizontally(tween(250)) { it }) {
                // the last tab id holds the chat while it slides out after the manager tab closed
                var last by remember { mutableStateOf(tab) }
                if (tab != null) last = tab
                last?.let { t ->
                    Box(Modifier.fillMaxSize().background(MaterialTheme.colorScheme.background)) {
                        ChatScreen(app, t, onBack = { chat = false }, title = "Manager")
                    }
                }
            }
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
/** One task table row, two lines for a phone: status and title, then project · owner · age, blockers, what it needs. */
@Composable
private fun BoardTaskRow(t: dev.tokenchat.remote.data.BoardRow, c: TokenColors, modifier: Modifier) {
    val done = t.state == "completed"
    val tone = when (t.state) { "plan_review" -> c.yellow; "in_progress" -> c.blue; "ready" -> c.green; "blocked" -> c.orange; else -> c.faint }
    Column(modifier.fillMaxWidth().padding(horizontal = 4.dp, vertical = 3.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(when (t.state) { "plan_review" -> "plan review"; "in_progress" -> "in progress"; "completed" -> "done"; else -> t.state },
                fontSize = 11.sp, color = tone, fontWeight = FontWeight.SemiBold,
                modifier = Modifier.background(tone.copy(alpha = .14f), RoundedCornerShape(6.dp)).padding(horizontal = 6.dp, vertical = 1.dp))
            Spacer(Modifier.width(8.dp))
            Text(t.title, fontSize = 13.sp, color = if (done) c.faint else c.text, maxLines = 1, overflow = TextOverflow.Ellipsis)
        }
        val meta = listOf(t.project, t.owner, t.age).filter { it.isNotEmpty() }.joinToString(" · ")
        Row {
            Text(meta, fontSize = 11.sp, color = c.faint, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f, fill = false))
            if (t.blockedBy.isNotEmpty()) Text("  after ${t.blockedBy}", fontSize = 11.sp, color = c.orange, maxLines = 1, overflow = TextOverflow.Ellipsis)
            if (t.needs.isNotEmpty()) Text("  ${t.needs}", fontSize = 11.sp, color = c.yellow, fontWeight = FontWeight.SemiBold, maxLines = 1)
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun OrgList(app: TokenChatApp, org: dev.tokenchat.remote.data.Msg.Org, onOpen: (Int) -> Unit, modifier: Modifier) {
    val c = LocalTokenColors.current
    val store = app.store
    val lines = remember(org) {
        val out = mutableListOf<OrgLine>()
        org.manager?.let { flatten(it, 0, out) }
        org.projects.filter { !it.dim }.forEach { flatten(it, 0, out) }
        // two PC tabs on one session id would be two lines with one key: LazyColumn throws on that
        out.distinctBy { it.node.key }
    }
    val chips = org.projects.filter { it.dim }
    if (lines.isEmpty() && chips.isEmpty() && org.tasks.isEmpty()) {
        Column(modifier.padding(32.dp), verticalArrangement = Arrangement.Center, horizontalAlignment = Alignment.CenterHorizontally) {
            Text("No open sessions", fontSize = 15.sp, color = c.dim)
            Spacer(Modifier.height(4.dp))
            Text("Open one from Sessions; it shows up here.", fontSize = 12.sp, color = c.faint, textAlign = TextAlign.Center)
        }
        return
    }
    LazyColumn(modifier, contentPadding = PaddingValues(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
        // the board's task table above the organogram: open tasks of every project, today's finished ones
        if (org.tasks.isNotEmpty()) {
            val open = org.tasks.count { it.state != "completed" }
            val yours = org.tasks.count { it.needs.isNotEmpty() }
            item(key = "tasks-head") {
                Text("Tasks · $open open · ${org.tasks.size - open} done today" + (if (yours > 0) " · $yours need you" else ""),
                    fontSize = 12.sp, fontWeight = FontWeight.SemiBold, color = c.faint,
                    modifier = Modifier.animateItem().padding(start = 4.dp, bottom = 2.dp))
            }
            org.tasks.forEach { t -> item(key = "task:" + t.id) { BoardTaskRow(t, c, Modifier.animateItem()) } }
            item(key = "tasks-end") {
                Column(Modifier.animateItem()) {
                    Spacer(Modifier.height(6.dp))
                    Box(Modifier.fillMaxWidth().height(1.dp).background(c.line.copy(alpha = .5f)))
                    Spacer(Modifier.height(8.dp))
                }
            }
        }
        lines.forEachIndexed { i, l ->
            item(key = l.node.key) {
                Column(Modifier.animateItem()) {
                    if (l.node.kind == "project" && i > 0) {   // a project starts a group: gap + hairline
                        Spacer(Modifier.height(6.dp))
                        Box(Modifier.fillMaxWidth().height(1.dp).background(c.line.copy(alpha = .5f)))
                        Spacer(Modifier.height(8.dp))
                    }
                    OrgCard(l.node, l.indent, c, onOpen = l.node.tab?.let { t -> { onOpen(t) } }, onRead = { store.toggleRead(l.node.key) },
                        onQueue = { store.toggleQueue(l.node.key) })
                }
            }
        }
        if (chips.isNotEmpty()) {
            item(key = "chips") {
                Column(Modifier.animateItem().padding(top = 14.dp)) {
                    Text("Parked only · ${chips.size} project${if (chips.size == 1) "" else "s"}", fontSize = 12.sp,
                        fontWeight = FontWeight.SemiBold, color = c.faint, modifier = Modifier.padding(start = 4.dp, bottom = 6.dp))
                    FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                        chips.forEach { p -> ChipPill(p, c, onRead = { store.toggleRead(p.key) }) }
                    }
                }
            }
        }
    }
}

/** A parked-only project as a pill: title, a waiting dot, and its read-comment count (tap toggles them). */
@Composable
private fun ChipPill(p: OrgNode, c: TokenColors, onRead: () -> Unit) {
    val shape = RoundedCornerShape(50)
    Row(Modifier.heightIn(min = 32.dp).background(c.inset, shape).border(.5.dp, c.line.copy(alpha = .6f), shape)
        .then(if (p.read > 0) Modifier.clickable(onClick = onRead) else Modifier).padding(horizontal = 12.dp),
        verticalAlignment = Alignment.CenterVertically) {
        if (p.status == "waiting") { Box(Modifier.size(6.dp).background(c.yellow, CircleShape)); Spacer(Modifier.width(6.dp)) }
        Text(p.title, fontSize = 13.sp, color = c.dim, maxLines = 1, overflow = TextOverflow.Ellipsis)
        if (p.read > 0) {
            Spacer(Modifier.width(6.dp))
            Icon(Icons.Filled.Check, contentDescription = null, tint = c.green.copy(alpha = .75f), modifier = Modifier.size(12.dp))
            Text("${p.read}", fontSize = 12.sp, color = c.green.copy(alpha = .75f), style = Tnum)
        }
    }
}

private fun dotOf(c: TokenColors, status: String): Color = when (status) {
    "running" -> c.green; "waiting" -> c.yellow; "asking" -> c.orange; "done" -> c.blue; "exited" -> c.ghost; else -> c.faint
}

/** Status dot: running pulses a soft ring, waiting/asking hold a still ring, the rest are plain. */
@Composable
private fun StatusDot(c: TokenColors, status: String, size: Int = 7) {
    val col = dotOf(c, status)
    Box(Modifier.size((size + 6).dp), contentAlignment = Alignment.Center) {
        when (status) {
            "running" -> {
                val t by rememberInfiniteTransition(label = "pulse").animateFloat(0f, 1f,
                    infiniteRepeatable(androidx.compose.animation.core.tween(1400, easing = LinearEasing)), label = "pulse")
                Box(Modifier.size((size + 6 * t).dp).alpha(.45f * (1 - t)).background(col, CircleShape))
            }
            "waiting", "asking" -> Box(Modifier.size((size + 6).dp).border(1.5.dp, col.copy(alpha = .45f), CircleShape))
        }
        Box(Modifier.size(size.dp).background(col, CircleShape))
    }
}

private const val STEP = 14   // dp per tree level

/** Tree rails: one vertical line per ancestor level and an elbow into this card; yellow when the card waits. The rails
 *  run past the row into the list's gaps so they read as continuous. */
private fun Modifier.rails(indent: Int, c: TokenColors, waits: Boolean): Modifier = if (indent == 0) this else drawBehind {
    val step = STEP.dp.toPx(); val w = 1.dp.toPx(); val gap = 4.dp.toPx()
    for (lv in 0 until indent) {
        val x = lv * step + step / 2
        val last = lv == indent - 1
        drawLine(if (last && waits) c.yellow else c.line, Offset(x, -gap), Offset(x, if (last) size.height / 2 else size.height + gap), w)
    }
    val x = (indent - 1) * step + step / 2
    drawLine(if (waits) c.yellow else c.line, Offset(x, size.height / 2), Offset(indent * step.toFloat(), size.height / 2), w)
}

@Composable
private fun OrgCard(n: OrgNode, indent: Int, c: TokenColors, onOpen: (() -> Unit)?, onRead: () -> Unit, onQueue: () -> Unit) {
    if (n.kind == "task") return TaskRow(n, indent, c)
    // a tap on a session card shows or hides its queued tasks; the open button opens its chat
    val peek = n.kind == "session"
    val flat = n.kind == "parked" || n.kind == "more"
    val head = n.kind == "manager" || n.kind == "project"
    val shape = RoundedCornerShape(if (flat) 6.dp else 12.dp)
    val ground = when {
        flat -> c.inset
        n.accent == "yellow" -> c.yellowTint
        n.accent == "green" && !head -> c.greenTint
        n.accent == "blue" && !head -> c.blueTint
        n.kind == "session" || n.kind == "comment" -> c.card
        else -> c.track
    }
    var m = Modifier.fillMaxWidth().rails(indent, c, n.waits).padding(start = (indent * STEP).dp)
    if (head) m = m.shadow(2.dp, shape, clip = false)
    m = m.background(ground, shape)
    if (!flat) m = m.border(.5.dp, if (n.accent == "yellow") c.yellow else c.line.copy(alpha = .6f), shape)
    m = m.then(Modifier.clip(shape))
    if (peek) m = m.clickable(onClick = onQueue) else if (onOpen != null) m = m.clickable(onClick = onOpen)
    Row(m.height(IntrinsicSize.Min).padding(start = 10.dp, end = 4.dp, top = 6.dp, bottom = 6.dp),
        verticalAlignment = Alignment.CenterVertically) {
        if (!flat) {
            Stripe(when (n.accent) { "yellow" -> c.yellow; "blue" -> c.blue; "green" -> c.green; else -> c.line }, Modifier.fillMaxHeight())
            Spacer(Modifier.width(8.dp))
        }
        when {
            n.kind == "comment" && n.status == "done" ->
                { Icon(Icons.Filled.Check, contentDescription = "read", tint = c.green, modifier = Modifier.size(14.dp)); Spacer(Modifier.width(7.dp)) }
            n.kind == "comment" ->
                { Icon(Icons.Filled.Email, contentDescription = null, tint = c.dim, modifier = Modifier.size(14.dp)); Spacer(Modifier.width(7.dp)) }
            n.kind == "project" ->
                { Icon(Icons.Filled.List, contentDescription = null, tint = c.dim, modifier = Modifier.size(16.dp)); Spacer(Modifier.width(6.dp)) }
            n.kind == "manager" ->
                { Icon(Icons.Filled.AccountCircle, contentDescription = null, tint = c.dim, modifier = Modifier.size(16.dp)); Spacer(Modifier.width(4.dp)); StatusDot(c, n.status); Spacer(Modifier.width(4.dp)) }
            !flat || n.status == "waiting" ->
                { StatusDot(c, n.status); Spacer(Modifier.width(5.dp)) }
        }
        Column(Modifier.weight(1f)) {
            Text(if (n.kind == "parked") "◦ ${n.title}" else n.title,
                fontSize = when (n.kind) { "manager" -> 16.sp; "parked", "more" -> 13.sp; else -> 14.sp },
                fontWeight = if (head) FontWeight.SemiBold else FontWeight.Normal,
                letterSpacing = if (n.kind == "project") .2.sp else androidx.compose.ui.unit.TextUnit.Unspecified,
                color = if (flat) c.dim else c.text, maxLines = if (n.kind == "comment") 3 else 1, overflow = TextOverflow.Ellipsis)
            if (n.sub.isNotEmpty())
                Text(n.sub, fontSize = 12.sp, maxLines = 1, overflow = TextOverflow.Ellipsis, style = Tnum,
                    color = if (n.sub.contains("stale")) c.orange else if (flat) c.faint else c.dim)
        }
        if (n.read > 0)
            Row(Modifier.heightIn(min = 48.dp).clickable(onClick = onRead).padding(horizontal = 8.dp), verticalAlignment = Alignment.CenterVertically) {
                Icon(Icons.Filled.Check, contentDescription = if (n.expanded) "Hide read comments" else "Show read comments",
                    tint = c.green.copy(alpha = if (n.expanded) 1f else .75f), modifier = Modifier.size(14.dp))
                Spacer(Modifier.width(2.dp))
                Text("${n.read}", fontSize = 12.sp, style = Tnum, color = c.green.copy(alpha = if (n.expanded) 1f else .75f))
            }
        if (peek && onOpen != null)
            IconButton(onClick = onOpen, modifier = Modifier.size(48.dp)) {
                Icon(Icons.AutoMirrored.Filled.ArrowForward, contentDescription = "Open ${n.title}", tint = c.dim, modifier = Modifier.size(20.dp))
            }
        else Spacer(Modifier.width(8.dp))
    }
}

/** A queued board task under its session card: status dot and plain title; "n more" / "nothing queued" is faint text. */
@Composable
private fun TaskRow(n: OrgNode, indent: Int, c: TokenColors) {
    Row(Modifier.fillMaxWidth().rails(indent, c, false).padding(start = (indent * STEP + 10).dp, end = 8.dp).heightIn(min = 32.dp),
        verticalAlignment = Alignment.CenterVertically) {
        n.state?.let { s ->
            Box(Modifier.size(6.dp).background(when (s) { "plan_review" -> c.orange; "ready" -> c.green; else -> c.faint }, CircleShape))
            Spacer(Modifier.width(8.dp))
        }
        Text(n.title, fontSize = 13.sp, maxLines = 1, overflow = TextOverflow.Ellipsis, color = if (n.state == null) c.faint else c.dim)
    }
}
