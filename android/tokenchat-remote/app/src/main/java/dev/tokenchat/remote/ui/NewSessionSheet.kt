package dev.tokenchat.remote.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Button
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.FilterChip
import androidx.compose.material3.FilterChipDefaults
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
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
import dev.tokenchat.remote.data.Msg
import dev.tokenchat.remote.ui.theme.LocalTokenColors

private val Models = listOf("" to "default", "opus" to "opus", "sonnet" to "sonnet", "haiku" to "haiku")
private val Efforts = listOf("" to "default", "low" to "low", "medium" to "medium", "high" to "high", "xhigh" to "xhigh", "max" to "max")

/** Recent folders (from the `projects` op), model and effort chips, first prompt, Start; jumps to the chat on `opened`. */
@OptIn(ExperimentalMaterial3Api::class, ExperimentalLayoutApi::class)
@Composable
fun NewSessionSheet(app: TokenChatApp, onDismiss: () -> Unit, onOpened: (Int) -> Unit) {
    val c = LocalTokenColors.current
    val store = app.store
    val projects by store.projects.collectAsStateWithLifecycle()
    var dir by remember { mutableStateOf<String?>(null) }
    var model by remember { mutableStateOf<String?>(null) }
    var effort by remember { mutableStateOf<String?>(null) }
    var query by remember { mutableStateOf("") }
    var prompt by remember { mutableStateOf("") }
    var waiting by remember { mutableStateOf(false) }
    var error by remember { mutableStateOf<String?>(null) }

    LaunchedEffect(Unit) { store.requestProjects() }
    LaunchedEffect(projects) {
        projects?.let { p ->
            if (model == null) model = p.model ?: ""
            if (effort == null) effort = p.effort ?: ""
            if (dir == null) dir = p.items.firstOrNull()?.path
        }
    }
    LaunchedEffect(Unit) {
        store.events.collect { e ->
            when (e) {
                is Msg.Opened -> if (waiting) { waiting = false; onOpened(e.tab) }
                is Msg.Error -> if (waiting && e.aid == null) { waiting = false; error = e.text }
                else -> Unit
            }
        }
    }

    ModalBottomSheet(onDismissRequest = onDismiss, sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true), containerColor = c.card) {
        Column(Modifier.fillMaxWidth().padding(horizontal = 16.dp).padding(bottom = 16.dp).imePadding(), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            Text("New session", fontSize = 20.sp, fontWeight = FontWeight.SemiBold, color = c.text)
            val items = projects?.items.orEmpty().filter { query.isBlank() || it.name.contains(query, true) || it.path.contains(query, true) }
            if ((projects?.items?.size ?: 0) > 6) OutlinedTextField(query, { query = it }, placeholder = { Text("Search folders") }, singleLine = true, modifier = Modifier.fillMaxWidth())
            if (projects == null) Text("Loading folders…", color = c.faint)
            LazyColumn(Modifier.fillMaxWidth().heightIn(max = 240.dp)) {
                items(items, key = { it.path }) { p ->
                    val on = p.path == dir
                    Row(
                        Modifier.fillMaxWidth().background(if (on) c.sel else Color.Transparent, RoundedCornerShape(10.dp)).clickable { dir = p.path }
                            .padding(horizontal = 12.dp, vertical = 10.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        Column(Modifier.weight(1f)) {
                            Text(p.name, color = c.text, fontWeight = if (on) FontWeight.SemiBold else FontWeight.Normal)
                            Text(p.path, color = c.faint, fontSize = 12.sp, maxLines = 1, overflow = TextOverflow.Ellipsis)
                        }
                        p.used?.let { Text(it, color = c.ghost, fontSize = 12.sp) }
                    }
                }
            }
            Chips("Model", Models, model ?: "") { model = it }
            Chips("Effort", Efforts, effort ?: "") { effort = it }
            OutlinedTextField(prompt, { prompt = it }, placeholder = { Text("First prompt") }, minLines = 2, maxLines = 6, modifier = Modifier.fillMaxWidth())
            error?.let { Text(it, color = c.red) }
            Button(
                onClick = {
                    val d = dir ?: return@Button
                    error = null
                    waiting = store.newSession(d, prompt.trim(), model?.ifEmpty { null }, effort?.ifEmpty { null })
                    if (!waiting) error = "Not connected."
                },
                enabled = dir != null && !waiting, modifier = Modifier.fillMaxWidth().height(52.dp),
            ) { Text(if (waiting) "Starting…" else "Start", fontWeight = FontWeight.SemiBold) }
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun Chips(label: String, options: List<Pair<String, String>>, value: String, onPick: (String) -> Unit) {
    val c = LocalTokenColors.current
    Column {
        Text(label, color = c.faint, fontSize = 12.sp)
        FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp)) {
            options.forEach { (v, l) ->
                FilterChip(
                    selected = v == value, onClick = { onPick(v) }, label = { Text(l) },
                    colors = FilterChipDefaults.filterChipColors(selectedContainerColor = c.blueTint, selectedLabelColor = c.text),
                )
            }
        }
    }
}
