package dev.tokenchat.remote.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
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
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.filled.Check
import androidx.compose.material.icons.filled.Edit
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.TopAppBarDefaults
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import dev.tokenchat.remote.TokenChatApp
import dev.tokenchat.remote.data.Msg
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
 *  sessions, then the parked-only projects. Any card takes a comment for the manager; the server pushes changes. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun OrgScreen(app: TokenChatApp, onBack: () -> Unit, onOpen: (Int) -> Unit) {
    val c = LocalTokenColors.current
    val store = app.store
    val org by store.org.collectAsStateWithLifecycle()
    var commenting by remember { mutableStateOf<OrgNode?>(null) }
    val ctx = LocalContext.current
    DisposableEffect(Unit) {
        store.openOrg()
        onDispose { store.closeOrg() }
    }
    LaunchedEffect(Unit) {
        store.events.collect { e ->
            if (e is Msg.Commented)
                android.widget.Toast.makeText(ctx, if (e.ok) "Comment sent to the manager" else "Not sent: ${e.error ?: "unknown"}",
                    android.widget.Toast.LENGTH_SHORT).show()
        }
    }
    val lines = remember(org) {
        val out = mutableListOf<OrgLine>()
        org?.let { o ->
            o.manager?.let { flatten(it, 0, out) }
            o.projects.filter { !it.dim }.forEach { flatten(it, 0, out) }
        }
        // two PC tabs on one session id would be two lines with one key: LazyColumn throws on that
        out.distinctBy { it.node.key }
    }
    val chips = org?.projects.orEmpty().filter { it.dim }

    Scaffold(
        containerColor = MaterialTheme.colorScheme.background,
        topBar = {
            TopAppBar(
                colors = TopAppBarDefaults.topAppBarColors(containerColor = MaterialTheme.colorScheme.background),
                navigationIcon = { IconButton(onClick = onBack) { Icon(Icons.AutoMirrored.Filled.ArrowBack, contentDescription = "Back", tint = c.dim) } },
                title = {
                    Column {
                        Text("Organogram", fontSize = 18.sp, fontWeight = FontWeight.SemiBold)
                        org?.header?.takeIf { it.isNotEmpty() }?.let { Text(it, fontSize = 12.sp, color = c.dim) }
                    }
                },
            )
        },
    ) { pad ->
        if (org == null) {
            Box(Modifier.padding(pad).fillMaxSize(), contentAlignment = Alignment.Center) { Text("Loading…", color = c.faint) }
            return@Scaffold
        }
        LazyColumn(Modifier.padding(pad).fillMaxSize(), contentPadding = PaddingValues(12.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
            items(lines, key = { it.node.key }) { l ->
                OrgCard(l.node, l.indent, c, onOpen = l.node.tab?.let { t -> { onOpen(t) } },
                    onComment = { commenting = l.node }, onRead = { store.toggleRead(l.node.key) })
            }
            if (chips.isNotEmpty()) {
                item(key = "chips-label") {
                    Text("Parked only · ${chips.size} project${if (chips.size == 1) "" else "s"}", fontSize = 12.sp,
                        fontWeight = FontWeight.SemiBold, color = c.faint, modifier = Modifier.padding(start = 4.dp, top = 14.dp, bottom = 2.dp))
                }
                items(chips, key = { it.key }) { p ->
                    OrgCard(p, 0, c, onOpen = null, onComment = { commenting = p }, onRead = { store.toggleRead(p.key) })
                }
            }
        }
    }

    commenting?.let { n ->
        var text by remember(n.key) { mutableStateOf("") }
        AlertDialog(
            onDismissRequest = { commenting = null },
            title = { Text("Comment on ${n.title}", fontSize = 16.sp, maxLines = 1, overflow = TextOverflow.Ellipsis) },
            text = {
                Column {
                    OutlinedTextField(text, { text = it }, Modifier.fillMaxWidth(), minLines = 2, maxLines = 6,
                        placeholder = { Text("What should the manager do?") })
                    Text("The manager reads it at its next idle turn.", fontSize = 12.sp, color = c.faint, modifier = Modifier.padding(top = 6.dp))
                }
            },
            confirmButton = {
                TextButton(enabled = text.isNotBlank(), onClick = {
                    if (!store.comment(n.key, text.trim()))
                        android.widget.Toast.makeText(ctx, "Offline: not sent", android.widget.Toast.LENGTH_SHORT).show()
                    commenting = null
                }) { Text("Send") }
            },
            dismissButton = { TextButton(onClick = { commenting = null }) { Text("Cancel") } },
        )
    }
}

private fun dotOf(c: TokenColors, status: String): Color = when (status) {
    "running" -> c.green; "waiting" -> c.yellow; "asking" -> c.orange; "done" -> c.blue; "exited" -> c.ghost; else -> c.faint
}

@Composable
private fun OrgCard(n: OrgNode, indent: Int, c: TokenColors, onOpen: (() -> Unit)?, onComment: () -> Unit, onRead: () -> Unit) {
    val flat = n.kind == "parked" || n.kind == "more"
    val chip = n.kind == "project" && n.dim
    val shape = RoundedCornerShape(if (flat) 4.dp else 8.dp)
    var m = Modifier.padding(start = (indent * 14).dp).fillMaxWidth()
        .background(if (flat) c.inset else if (n.kind == "session" || n.kind == "comment") c.card else c.track, shape)
    if (!flat) m = m.border(1.dp, if (n.accent == "yellow") c.yellow else c.line, shape)
    if (onOpen != null) m = m.clickable(onClick = onOpen)
    Row(m.height(IntrinsicSize.Min).padding(start = if (flat) 10.dp else 8.dp, end = 4.dp, top = if (flat) 4.dp else 6.dp, bottom = if (flat) 4.dp else 6.dp),
        verticalAlignment = Alignment.CenterVertically) {
        if (!flat) {
            Stripe(when (n.accent) { "yellow" -> c.yellow; "blue" -> c.blue; "green" -> c.green; else -> c.line }, Modifier.fillMaxHeight())
            Spacer(Modifier.width(10.dp))
        }
        when {
            n.kind == "comment" && n.status == "done" ->
                { Icon(Icons.Filled.Check, contentDescription = "read", tint = c.green, modifier = Modifier.size(13.dp)); Spacer(Modifier.width(7.dp)) }
            !flat && n.kind != "project" || n.status == "waiting" ->
                { Box(Modifier.size(7.dp).background(dotOf(c, n.status), CircleShape)); Spacer(Modifier.width(8.dp)) }
        }
        Column(Modifier.weight(1f)) {
            Text(if (n.kind == "parked") "◦ ${n.title}" else n.title, fontSize = if (flat) 13.sp else 14.sp,
                fontWeight = if (n.kind == "manager" || n.kind == "project") FontWeight.SemiBold else FontWeight.Normal,
                color = if (flat) c.dim else c.text, maxLines = if (n.kind == "comment") 3 else 1, overflow = TextOverflow.Ellipsis)
            if (n.sub.isNotEmpty())
                Text(n.sub, fontSize = 12.sp, maxLines = 1, overflow = TextOverflow.Ellipsis,
                    color = if (n.sub.contains("stale")) c.orange else if (flat) c.faint else c.dim)
        }
        if (n.read > 0)
            Row(Modifier.clickable(onClick = onRead).padding(horizontal = 6.dp, vertical = 8.dp), verticalAlignment = Alignment.CenterVertically) {
                Icon(Icons.Filled.Check, contentDescription = if (n.expanded) "Hide read comments" else "Show read comments",
                    tint = c.green.copy(alpha = if (n.expanded) 1f else .75f), modifier = Modifier.size(13.dp))
                Spacer(Modifier.width(2.dp))
                Text("${n.read}", fontSize = 12.sp, color = c.green.copy(alpha = if (n.expanded) 1f else .75f))
            }
        if (n.canComment)
            IconButton(onClick = onComment, modifier = Modifier.size(36.dp)) {
                Icon(Icons.Filled.Edit, contentDescription = "Comment on ${n.title}", tint = c.faint, modifier = Modifier.size(16.dp))
            }
        else if (!flat && !chip) Spacer(Modifier.width(8.dp))
    }
}
