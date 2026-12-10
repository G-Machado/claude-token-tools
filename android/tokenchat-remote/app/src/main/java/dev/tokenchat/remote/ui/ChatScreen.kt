package dev.tokenchat.remote.ui

import android.content.Intent
import android.speech.RecognizerIntent
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import dev.tokenchat.remote.ui.components.rememberHaptics
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.ime
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import android.net.Uri
import android.widget.Toast
import androidx.activity.result.PickVisualMediaRequest
import dev.tokenchat.remote.data.AttachLoader
import dev.tokenchat.remote.data.AttachRules
import dev.tokenchat.remote.data.Attachment
import dev.tokenchat.remote.data.Snippets
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.IconButton
import androidx.compose.material3.Icon
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.filled.ArrowBack
import androidx.compose.material.icons.filled.Close
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Text
import androidx.compose.material3.TextField
import androidx.compose.material3.TextFieldDefaults
import androidx.compose.material3.TopAppBar
import androidx.compose.material3.TopAppBarDefaults
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import dev.tokenchat.remote.TokenChatApp
import dev.tokenchat.remote.data.ConnState
import dev.tokenchat.remote.data.Row
import dev.tokenchat.remote.data.SideRow
import dev.tokenchat.remote.data.Target
import dev.tokenchat.remote.ui.components.ConnectionPill
import dev.tokenchat.remote.ui.components.Stripe
import dev.tokenchat.remote.ui.components.ToolSheet
import dev.tokenchat.remote.ui.components.TranscriptRow
import dev.tokenchat.remote.ui.theme.LocalTokenColors
import dev.tokenchat.remote.ui.theme.cssColor
import kotlinx.coroutines.launch

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun ChatScreen(app: TokenChatApp, tabId: Int, onBack: () -> Unit, incoming: Shared? = null, onIncomingUsed: () -> Unit = {}, onSwitch: (Int) -> Unit = {},
    title: String? = null, header: (@Composable () -> Unit)? = null, bottomBar: (@Composable () -> Unit)? = null) {
    val c = LocalTokenColors.current
    val store = app.store
    LaunchedEffect(tabId) { store.select(tabId) }
    val shown = store.tabs.collectAsStateWithLifecycle().value.firstOrNull { it.id == tabId }
    LaunchedEffect(shown?.last) { shown?.let { app.settings.reads.markRead(it) } }   // what you are looking at is read
    val rows by store.rows.collectAsStateWithLifecycle()
    val tabs by store.tabs.collectAsStateWithLifecycle()
    val side by store.side.collectAsStateWithLifecycle()
    val conn by store.state.collectAsStateWithLifecycle()
    val outbox by store.outbox.collectAsStateWithLifecycle()
    val queued = outbox.filter { it.tab == tabId }
    val tab = tabs.firstOrNull { it.id == tabId }
    val fig = side.filterIsInstance<SideRow.Session>().firstOrNull { it.tab == tabId }?.row
    val list = rememberLazyListState()
    val scope = rememberCoroutineScope()
    var sheet by remember { mutableStateOf<Row.Tool?>(null) }
    var draft by rememberSaveable(tabId) { mutableStateOf(app.settings.draft(tabId)) }
    LaunchedEffect(tabId, draft) { app.settings.saveDraft(tabId, draft) }   // drafts survive leaving the chat and process death
    val haptics = rememberHaptics()
    val ctx = LocalContext.current
    val settings by app.settings.value.collectAsStateWithLifecycle()
    // attachments live with the screen only: megabytes are not worth persisting across process death
    var files by remember(tabId) { mutableStateOf(listOf<Attachment>()) }
    var loading by remember(tabId) { mutableIntStateOf(0) }
    fun attach(uris: List<Uri>) {
        if (uris.isEmpty()) return
        loading += uris.size
        scope.launch {
            for (u in uris) {
                val r = withContext(Dispatchers.IO) { runCatching { AttachLoader.load(ctx, u) } }
                loading--
                val why = r.fold({ a -> AttachRules.refuse(files, a)?.also { } ?: run { files = files + a; null } }, { it.message ?: "could not attach" })
                if (why != null) Toast.makeText(ctx, why, Toast.LENGTH_SHORT).show()
            }
        }
    }
    LaunchedEffect(incoming) {
        val s = incoming ?: return@LaunchedEffect
        if (s.text.isNotBlank()) draft = Snippets.insert(draft, s.text)
        attach(s.uris)
        onIncomingUsed()
    }

    // reverseLayout: index 0 is the newest row, at the bottom; "at bottom" = first item visible
    val reversed = remember(rows) { rows.asReversed() }
    val atBottom by remember { derivedStateOf { list.firstVisibleItemIndex == 0 && list.firstVisibleItemScrollOffset < 60 } }
    var seen by remember(tabId) { mutableIntStateOf(0) }
    LaunchedEffect(rows.size, atBottom) { if (atBottom) seen = rows.size }
    val unseen = (rows.size - seen).coerceAtLeast(0)
    LaunchedEffect(rows.lastOrNull()) { if (atBottom && rows.isNotEmpty()) list.scrollToItem(0) }

    // a reply chip sends its word to the tab the item names (its title in the text), else to this chat
    val reply: (String, String) -> Unit = { item, word ->
        val to = tabs.firstOrNull { t -> t.id != tabId && !t.readOnly && t.title.length >= 4 && item.contains(t.title, ignoreCase = true) }
        store.send(to?.id ?: tabId, word)
        haptics.tick()
        Toast.makeText(ctx, "Sent \"$word\" to ${to?.title ?: "this chat"}", Toast.LENGTH_SHORT).show()
    }
    androidx.compose.runtime.CompositionLocalProvider(dev.tokenchat.remote.ui.components.LocalReply provides reply) {
    // the section bar steps aside while typing, so the composer sits on the keyboard as on a plain chat
    val imeOpen = WindowInsets.ime.getBottom(LocalDensity.current) > 0
    val barShown = bottomBar != null && !imeOpen
    Scaffold(
        containerColor = MaterialTheme.colorScheme.background,
        bottomBar = { if (barShown) bottomBar() },
        topBar = {
          Column(Modifier.background(MaterialTheme.colorScheme.background)) {
            TopAppBar(
                colors = TopAppBarDefaults.topAppBarColors(containerColor = MaterialTheme.colorScheme.background),
                navigationIcon = { IconButton(onClick = onBack) { Icon(Icons.AutoMirrored.Filled.ArrowBack, contentDescription = "Back", tint = c.dim) } },
                title = {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Stripe(cssColor(tab?.color, c.faint), Modifier.height(32.dp))
                        Spacer(Modifier.width(10.dp))
                        Column(Modifier.weight(1f)) {
                            var full by remember { mutableStateOf(false) }
                            Text(title ?: tab?.title ?: "session", fontSize = 17.sp, fontWeight = FontWeight.SemiBold, maxLines = if (full) 4 else 1,
                                overflow = TextOverflow.Ellipsis, modifier = Modifier.clickable { full = !full })
                            val sub = listOfNotNull(
                                tab?.let { if (it.waiting) "waiting" else if (it.working) "running" else it.state },
                                fig?.ctx?.let { "$it ctx" }, fig?.spend,
                            ).joinToString(" · ")
                            Text(sub, fontSize = 12.sp, color = if (tab?.waiting == true) c.yellow else c.faint, maxLines = 1)
                        }
                        tab?.project?.let {
                            Text(it, fontSize = 11.sp, color = c.dim, maxLines = 1, modifier = Modifier.background(c.card, RoundedCornerShape(50)).padding(horizontal = 8.dp, vertical = 3.dp))
                        }
                    }
                },
                actions = { if (conn !is ConnState.Live) ConnectionPill(conn, Modifier.padding(end = 8.dp)) },
            )
            dev.tokenchat.remote.ui.components.SessionStrip(app, tabId, onSwitch)
          }
        },
    ) { pad ->
        Column(Modifier.padding(pad).fillMaxSize().imePadding()) {
            dev.tokenchat.remote.ui.components.ConnectionHint(app, conn)
            header?.invoke()
            Box(Modifier.weight(1f).fillMaxWidth()) {
                LazyColumn(state = list, reverseLayout = true, modifier = Modifier.fillMaxSize(), verticalArrangement = Arrangement.Top) {
                    item(key = "pad") { Spacer(Modifier.height(8.dp)) }
                    items(queued.asReversed(), key = { "q${it.id}" }) { q -> QueuedRow(q.text, onCancel = { store.unqueue(q.id) }) }
                    items(reversed, key = { it.id }) { r ->
                        TranscriptRow(r, actions = { actionsFor(app, Target.InTab(tabId, it.id)) }, onTool = { sheet = it })
                    }
                    if (rows.isEmpty()) item(key = "empty") {
                        Text(if (conn is ConnState.Live) "Loading…" else "Offline", color = c.faint, modifier = Modifier.padding(24.dp))
                    }
                }
                androidx.compose.animation.AnimatedVisibility(!atBottom, enter = fadeIn(), exit = fadeOut(), modifier = Modifier.align(Alignment.BottomCenter).padding(bottom = 12.dp)) {
                    Text(
                        if (unseen > 0) "↓ $unseen new" else "↓",
                        color = Color.White, fontSize = 13.sp, fontWeight = FontWeight.Medium,
                        modifier = Modifier.background(c.blue, RoundedCornerShape(50)).clickable { scope.launch { list.animateScrollToItem(0) } }
                            .padding(horizontal = 14.dp, vertical = 7.dp),
                    )
                }
            }
            if (tab?.readOnly != true) Composer(
                text = draft, onText = { draft = it },
                working = tab?.working == true, live = conn is ConnState.Live, queued = queued.size,
                files = files, loading = loading, snippets = settings.snippets,
                onAttach = ::attach, onRemove = { a -> files = files - a },
                onSend = {
                    haptics.tick()
                    if (files.isNotEmpty()) {
                        if (!store.send(tabId, draft.trim(), files)) { Toast.makeText(ctx, "Not sent — attachments need the connection", Toast.LENGTH_SHORT).show(); return@Composer }
                        files = emptyList()
                    } else store.send(tabId, draft.trim())
                    draft = ""; scope.launch { list.animateScrollToItem(0) }
                },
                onStop = { haptics.reject(); store.stop(tabId) },
                insetBottom = !barShown,
            )
        }
    }
    }
    sheet?.let { t -> ToolSheet(t) { sheet = null } }
}

/** Grows to 6 lines; Send morphs into Stop while the turn runs and nothing is typed or attached.
 *  Above it: pending files (tap ✕ to drop) and the snippet chips (tap inserts). */
@Composable
private fun Composer(
    text: String, onText: (String) -> Unit, working: Boolean, live: Boolean, queued: Int,
    files: List<Attachment>, loading: Int, snippets: List<String>, onAttach: (List<Uri>) -> Unit, onRemove: (Attachment) -> Unit,
    onSend: () -> Unit, onStop: () -> Unit, insetBottom: Boolean = true,
) {
    val c = LocalTokenColors.current
    val stop = working && text.isBlank() && files.isEmpty()
    val canSend = (text.isNotBlank() || files.isNotEmpty()) && loading == 0 && (files.isEmpty() || live)
    val media = rememberLauncherForActivityResult(ActivityResultContracts.PickMultipleVisualMedia(AttachRules.MAX_FILES)) { onAttach(it) }
    val docs = rememberLauncherForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { onAttach(it) }
    var pickMenu by remember { mutableStateOf(false) }
    // system speech recognizer: no RECORD_AUDIO permission, the recognizer app holds it
    val speech = rememberLauncherForActivityResult(ActivityResultContracts.StartActivityForResult()) { r ->
        r.data?.getStringArrayListExtra(RecognizerIntent.EXTRA_RESULTS)?.firstOrNull()?.let { said ->
            onText(if (text.isBlank()) said else text.trimEnd() + " " + said)
        }
    }
    val ctx = LocalContext.current
    val canSpeak = remember { Intent(RecognizerIntent.ACTION_RECOGNIZE_SPEECH).resolveActivity(ctx.packageManager) != null }
    Column(Modifier.fillMaxWidth().background(c.card).then(if (insetBottom) Modifier.navigationBarsPadding() else Modifier)) {
    if (files.isNotEmpty() || loading > 0) LazyRow(
        Modifier.fillMaxWidth().padding(start = 10.dp, end = 10.dp, top = 8.dp), horizontalArrangement = Arrangement.spacedBy(6.dp),
    ) {
        items(files, key = { it.name + it.bytes + it.b64.length }) { f ->
            Row(Modifier.background(c.inset, RoundedCornerShape(50)).padding(start = 10.dp), verticalAlignment = Alignment.CenterVertically) {
                Text((if (f.mime.startsWith("image/")) "🖼 " else if (f.mime == "application/pdf") "📄 " else "📝 ") + f.name,
                    fontSize = 12.sp, color = c.dim, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.width(140.dp))
                IconButton(onClick = { onRemove(f) }) { Icon(Icons.Filled.Close, contentDescription = "Remove ${f.name}", tint = c.faint, modifier = Modifier.size(16.dp)) }
            }
        }
        if (loading > 0) item(key = "loading") { Text("Attaching…", fontSize = 12.sp, color = c.faint, modifier = Modifier.padding(vertical = 6.dp)) }
    }
    if (snippets.isNotEmpty()) LazyRow(
        Modifier.fillMaxWidth().padding(top = 8.dp), horizontalArrangement = Arrangement.spacedBy(6.dp),
        contentPadding = androidx.compose.foundation.layout.PaddingValues(horizontal = 10.dp),
    ) {
        items(snippets) { s ->
            Text(s, fontSize = 13.sp, color = c.dim, maxLines = 1, overflow = TextOverflow.Ellipsis,
                modifier = Modifier.background(c.inset, RoundedCornerShape(50)).clickable { onText(Snippets.insert(text, s)) }
                    .padding(horizontal = 12.dp, vertical = 6.dp).widthIn(max = 220.dp))
        }
    }
    Row(
        Modifier.fillMaxWidth().padding(horizontal = 10.dp, vertical = 8.dp),
        verticalAlignment = Alignment.Bottom,
    ) {
        Box {
            IconButton(onClick = { pickMenu = true }, modifier = Modifier.size(48.dp).semantics { contentDescription = "Attach a photo or file" }) { Text("📎", fontSize = 20.sp) }
            androidx.compose.material3.DropdownMenu(pickMenu, onDismissRequest = { pickMenu = false }) {
                androidx.compose.material3.DropdownMenuItem(text = { Text("Photos") }, onClick = {
                    pickMenu = false; media.launch(PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageOnly))
                })
                androidx.compose.material3.DropdownMenuItem(text = { Text("Files (PDF, image, text)") }, onClick = {
                    pickMenu = false; docs.launch(AttachRules.accepted)
                })
            }
        }
        TextField(
            value = text, onValueChange = onText, maxLines = 6,
            placeholder = { Text(if (live) "Message" else "Offline — sends when back", color = c.ghost) },
            colors = TextFieldDefaults.colors(
                focusedContainerColor = c.inset, unfocusedContainerColor = c.inset,
                focusedIndicatorColor = Color.Transparent, unfocusedIndicatorColor = Color.Transparent,
            ),
            shape = RoundedCornerShape(22.dp), modifier = Modifier.weight(1f),
        )
        if (canSpeak && text.isBlank() && files.isEmpty() && !stop) {
            IconButton(onClick = {
                speech.launch(Intent(RecognizerIntent.ACTION_RECOGNIZE_SPEECH)
                    .putExtra(RecognizerIntent.EXTRA_LANGUAGE_MODEL, RecognizerIntent.LANGUAGE_MODEL_FREE_FORM))
            }, modifier = Modifier.size(52.dp).semantics { contentDescription = "Dictate a message" }) { Text("🎙", fontSize = 20.sp) }
        }
        Spacer(Modifier.width(8.dp))
        Button(
            onClick = { if (stop) onStop() else onSend() },
            enabled = stop || canSend,
            shape = CircleShape, modifier = Modifier.size(52.dp).semantics { contentDescription = if (stop) "Stop the turn" else "Send" },
            contentPadding = androidx.compose.foundation.layout.PaddingValues(0.dp),
            colors = ButtonDefaults.buttonColors(containerColor = if (stop) c.red else c.blue, contentColor = Color.White),
        ) { Text(if (stop) "■" else "↑", fontSize = if (stop) 18.sp else 22.sp, fontWeight = FontWeight.Bold) }
    }
    }
}

/** A prompt waiting in the outbox: dashed-looking bubble, "Queued", tap ✕ to drop it. */
@Composable
private fun QueuedRow(text: String, onCancel: () -> Unit) {
    val c = LocalTokenColors.current
    Row(Modifier.fillMaxWidth().padding(horizontal = 12.dp, vertical = 4.dp), horizontalArrangement = Arrangement.End, verticalAlignment = Alignment.CenterVertically) {
        Column(Modifier.weight(1f, fill = false).background(c.inset, RoundedCornerShape(16.dp)).padding(horizontal = 12.dp, vertical = 8.dp)) {
            Text(text, color = c.dim, fontSize = 15.sp)
            Text("Queued · sends when back online", color = c.faint, fontSize = 11.sp)
        }
        IconButton(onClick = onCancel) { Icon(Icons.Filled.Close, contentDescription = "Drop queued message", tint = c.faint, modifier = Modifier.size(18.dp)) }
    }
}
