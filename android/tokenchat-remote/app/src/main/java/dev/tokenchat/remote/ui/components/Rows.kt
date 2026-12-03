package dev.tokenchat.remote.ui.components

import androidx.compose.animation.animateContentSize
import androidx.compose.animation.core.animateFloat
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.IntrinsicSize
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.selection.SelectionContainer
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import dev.tokenchat.remote.data.Row as RowData
import dev.tokenchat.remote.ui.theme.LocalTokenColors
import dev.tokenchat.remote.ui.theme.MonoStyle

/** What a card's buttons do; bound to a tab row or an attention `aid` by the caller. */
interface CardActions {
    fun permission(decision: String)
    fun answer(answers: Map<String, String>)
    fun decline()
    fun card(key: String)
}

/** One transcript row, any kind (mirrors RemoteProjection.Body). [actions] binds a prompt row's buttons. */
@Composable
fun TranscriptRow(row: RowData, actions: (RowData) -> CardActions, onTool: (RowData.Tool) -> Unit, modifier: Modifier = Modifier) {
    val c = LocalTokenColors.current
    Box(modifier.alpha(if (row.renewal) 0.6f else 1f)) {
        when (row) {
            is RowData.User -> UserBubble(row)
            is RowData.Text -> Markdown(row.text + if (row.streaming) " ▍" else "", Modifier.padding(horizontal = 16.dp, vertical = 4.dp))
            is RowData.Thinking -> ThinkingRow(row)
            is RowData.Tool -> ToolLine(row, onTool, Modifier.padding(horizontal = 16.dp))
            is RowData.Group -> GroupRow(row, actions, onTool)
            is RowData.Segment -> Column(Modifier.padding(horizontal = 12.dp, vertical = 4.dp)) {
                row.header?.let { Text(it, color = c.faint, fontSize = 12.sp, fontWeight = FontWeight.Medium, modifier = Modifier.padding(start = 4.dp, bottom = 2.dp)) }
                Column(Modifier.border(1.dp, c.line, RoundedCornerShape(10.dp)).padding(vertical = 6.dp)) {
                    row.children.forEach { TranscriptRow(it, actions, onTool) }
                }
            }
            is RowData.Note -> NoteRow(row)
            is RowData.Turn -> TurnChip(row)
            is RowData.Permission -> PermissionCard(row, actions(row), Modifier.padding(horizontal = 12.dp, vertical = 6.dp))
            is RowData.QuestionRow -> QuestionCard(row, actions(row), Modifier.padding(horizontal = 12.dp, vertical = 6.dp))
            is RowData.Card -> InfoCard(row, actions(row), Modifier.padding(horizontal = 12.dp, vertical = 6.dp))
            is RowData.Unknown -> Text("· ${row.type ?: row.k ?: "item"}", color = c.ghost, fontSize = 12.sp, modifier = Modifier.padding(horizontal = 16.dp))
        }
    }
}

@Composable
private fun UserBubble(r: RowData.User) {
    val c = LocalTokenColors.current
    Row(Modifier.fillMaxWidth().padding(start = 48.dp, end = 12.dp, top = 8.dp, bottom = 4.dp), horizontalArrangement = Arrangement.End) {
        Column(Modifier.background(c.sel, RoundedCornerShape(16.dp, 16.dp, 4.dp, 16.dp)).padding(horizontal = 14.dp, vertical = 10.dp)) {
            SelectionContainer { Text(r.text, style = MaterialTheme.typography.bodyLarge, color = c.text) }
            r.files.forEach { Text("📎 " + it.substringAfterLast('/').substringAfterLast('\\'), color = c.faint, fontSize = 12.sp) }
        }
    }
}

@Composable
private fun ThinkingRow(r: RowData.Thinking) {
    val c = LocalTokenColors.current
    var open by rememberSaveable(r.id) { mutableStateOf(false) }
    Column(Modifier.fillMaxWidth().clickable { open = !open }.padding(horizontal = 16.dp, vertical = 6.dp).animateContentSize()) {
        Text((if (open) "▾ " else "▸ ") + if (r.streaming) "Thinking…" else "Thought", color = c.faint, fontSize = 14.sp)
        if (open) Text(r.text, color = c.faint, style = MaterialTheme.typography.bodyMedium, modifier = Modifier.padding(start = 14.dp, top = 4.dp))
    }
}

/** verb · subject · tokens · ✓/✗, one line. */
@Composable
fun ToolLine(r: RowData.Tool, onTool: (RowData.Tool) -> Unit, modifier: Modifier = Modifier) {
    val c = LocalTokenColors.current
    val mark = when {
        r.running -> "…"
        r.interrupted -> "⊘"
        r.error -> "✗"
        else -> "✓"
    }
    val markColor = when { r.running -> c.blue; r.error || r.interrupted -> c.red; else -> c.green }
    Row(
        modifier.fillMaxWidth().clickable { onTool(r) }.padding(vertical = 5.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Text(mark, color = markColor, fontSize = 13.sp, modifier = Modifier.width(18.dp))
        Text(r.verb, color = c.dim, fontWeight = FontWeight.Medium, fontSize = 14.sp)
        Spacer(Modifier.width(6.dp))
        Text(
            r.subject ?: r.command ?: "", color = c.faint, fontSize = 14.sp, maxLines = 1, overflow = TextOverflow.Ellipsis,
            modifier = Modifier.weight(1f),
        )
        r.outcome?.let { Text(it, color = c.ghost, fontSize = 12.sp, maxLines = 1, modifier = Modifier.padding(start = 6.dp).widthIn(max = 110.dp), overflow = TextOverflow.Ellipsis) }
        r.tokens?.let { Text(it, color = if (r.big) c.orange else c.ghost, fontSize = 12.sp, modifier = Modifier.padding(start = 6.dp)) }
    }
}

@Composable
private fun GroupRow(g: RowData.Group, actions: (RowData) -> CardActions, onTool: (RowData.Tool) -> Unit) {
    val c = LocalTokenColors.current
    var open by rememberSaveable(g.id) { mutableStateOf(false) }
    val shimmer = if (g.running) {
        val t = androidx.compose.animation.core.rememberInfiniteTransition(label = "g")
        val a by t.animateFloat(0.5f, 1f, androidx.compose.animation.core.infiniteRepeatable(androidx.compose.animation.core.tween(800), androidx.compose.animation.core.RepeatMode.Reverse), label = "a")
        a
    } else 1f
    Column(Modifier.fillMaxWidth().padding(horizontal = 16.dp).animateContentSize()) {
        Row(Modifier.fillMaxWidth().clickable { open = !open }.padding(vertical = 6.dp), verticalAlignment = Alignment.CenterVertically) {
            Text(if (open) "▾" else "▸", color = c.faint, modifier = Modifier.width(18.dp))
            Text(g.title, color = if (g.failed) c.red else c.dim, fontWeight = FontWeight.Medium, fontSize = 14.sp, modifier = Modifier.alpha(shimmer))
            g.aside?.let { Text("  $it", color = c.faint, fontSize = 13.sp, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f, fill = false)) }
            Spacer(Modifier.weight(1f))
            g.tokens?.let { Text(it, color = if (g.big) c.orange else c.ghost, fontSize = 12.sp) }
        }
        if (open) Column(Modifier.padding(start = 10.dp)) {
            g.children.forEach { ch ->
                if (ch is RowData.Tool) ToolLine(ch, onTool) else TranscriptRow(ch, actions, onTool)
            }
        }
    }
}

@Composable
private fun NoteRow(n: RowData.Note) {
    val c = LocalTokenColors.current
    val color = when (n.kind) { "Error" -> c.red; "Warning" -> c.orange; else -> c.faint }
    var open by rememberSaveable(n.id) { mutableStateOf(false) }
    Column(Modifier.fillMaxWidth().clickable(enabled = n.detail != null) { open = !open }.padding(horizontal = 16.dp, vertical = 4.dp)) {
        Text(n.text, color = color, fontSize = 13.sp)
        if (open && n.detail != null) Text(n.detail, color = c.faint, style = MonoStyle)
    }
}

@Composable
private fun TurnChip(t: RowData.Turn) {
    val c = LocalTokenColors.current
    Row(Modifier.fillMaxWidth().padding(vertical = 6.dp), horizontalArrangement = Arrangement.Center) {
        Text(
            t.summary, color = if (t.error) c.red else c.faint, fontSize = 12.sp,
            modifier = Modifier.background(if (t.error) c.red.copy(alpha = 0.12f) else c.card, RoundedCornerShape(50)).padding(horizontal = 12.dp, vertical = 4.dp),
        )
    }
}

// ---- prompt cards --------------------------------------------------------------------------------

/** A card with a coloured left edge (the TokenChat look). */
@Composable
fun EdgeCard(edge: Color, modifier: Modifier = Modifier, content: @Composable () -> Unit) {
    val c = LocalTokenColors.current
    Row(modifier.fillMaxWidth().height(IntrinsicSize.Min).background(c.card, RoundedCornerShape(12.dp))) {
        Box(Modifier.width(4.dp).fillMaxHeight().background(edge, RoundedCornerShape(topStart = 12.dp, bottomStart = 12.dp)))
        Column(Modifier.weight(1f).padding(14.dp)) { content() }
    }
}

@Composable
fun PermissionCard(p: RowData.Permission, a: CardActions, modifier: Modifier = Modifier, compact: Boolean = false) {
    val c = LocalTokenColors.current
    EdgeCard(if (p.pending) c.orange else c.line, modifier) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Text(p.tool, fontWeight = FontWeight.SemiBold, color = c.text, fontSize = 15.sp)
            if (!p.pending) Text(
                "  " + when (p.state) { "Allowed" -> "allowed ✓"; "AllowedForSession" -> "allowed for session ✓"; "Denied" -> "denied ✗"; else -> p.state.lowercase() },
                color = if (p.state == "Denied") c.red else if (p.state.startsWith("Allowed")) c.green else c.faint, fontSize = 13.sp,
            )
        }
        p.summary?.let { Text(it, style = MonoStyle, color = c.dim, maxLines = if (compact) 3 else 12, overflow = TextOverflow.Ellipsis, modifier = Modifier.padding(top = 4.dp)) }
        if (p.diff.isNotEmpty() && (!compact || p.pending)) {
            Column(
                Modifier.padding(top = 8.dp).fillMaxWidth().heightIn(max = if (compact) 140.dp else 320.dp)
                    .background(c.inset, RoundedCornerShape(6.dp)).verticalScroll(rememberScrollState()).horizontalScroll(rememberScrollState()),
            ) {
                p.diff.forEach { l ->
                    val (bg, sign) = when (l.kind) { "Add" -> c.diffAdd to "+"; "Del" -> c.diffDel to "-"; else -> Color.Transparent to " " }
                    Text("$sign ${l.text}", style = MonoStyle, color = c.text, softWrap = false, modifier = Modifier.background(bg).padding(horizontal = 6.dp))
                }
            }
            p.diffNote?.let { Text(it, color = c.faint, fontSize = 12.sp, modifier = Modifier.padding(top = 2.dp)) }
        }
        if (p.pending) {
            val h = rememberHaptics()
            Row(Modifier.padding(top = 12.dp).fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                Button(
                    onClick = { h.confirm(); a.permission("Allowed") }, modifier = Modifier.weight(1f).height(48.dp),
                    colors = ButtonDefaults.buttonColors(containerColor = c.green, contentColor = Color.Black),
                ) { Text("Allow", fontWeight = FontWeight.SemiBold) }
                OutlinedButton(
                    onClick = { h.reject(); a.permission("Denied") }, modifier = Modifier.weight(1f).height(48.dp),
                    colors = ButtonDefaults.outlinedButtonColors(contentColor = c.red),
                ) { Text("Deny", fontWeight = FontWeight.SemiBold) }
            }
            p.sessionLabel?.let {
                TextButton(onClick = { h.confirm(); a.permission("AllowedForSession") }, modifier = Modifier.fillMaxWidth()) { Text(it, color = c.dim) }
            }
        }
    }
}

/** Yellow edge and pills, recommended first, checks for multi-select, an "Other" field. */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun QuestionCard(q: RowData.QuestionRow, a: CardActions, modifier: Modifier = Modifier) {
    val c = LocalTokenColors.current
    val picks = remember(q.id, q.questions) { mutableStateMapOf<Int, Set<String>>() }
    val other = remember(q.id, q.questions) { mutableStateMapOf<Int, String>() }
    EdgeCard(if (q.pending) c.yellow else c.line, modifier) {
        q.questions.forEachIndexed { qi, qq ->
            if (qi > 0) Spacer(Modifier.height(12.dp))
            qq.header?.let { Text(it.uppercase(), color = c.yellow, fontSize = 11.sp, fontWeight = FontWeight.SemiBold, letterSpacing = 0.8.sp) }
            Text(qq.text, color = c.text, style = MaterialTheme.typography.bodyLarge, modifier = Modifier.padding(top = 2.dp, bottom = 8.dp))
            if (q.pending) {
                val opts = qq.options.sortedByDescending { it.recommended }
                Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
                    opts.forEach { o ->
                        val on = o.label in (picks[qi] ?: emptySet())
                        Column(
                            Modifier.fillMaxWidth()
                                .background(if (on) c.yellowTint else Color.Transparent, RoundedCornerShape(10.dp))
                                .border(1.dp, if (on) c.yellow else c.yellow.copy(alpha = 0.35f), RoundedCornerShape(10.dp))
                                .clickable {
                                    val cur = picks[qi] ?: emptySet()
                                    picks[qi] = if (qq.multi) (if (on) cur - o.label else cur + o.label) else setOf(o.label)
                                    if (!qq.multi) other.remove(qi)
                                }
                                .padding(horizontal = 12.dp, vertical = 10.dp),
                        ) {
                            Row(verticalAlignment = Alignment.CenterVertically) {
                                if (qq.multi) Text(if (on) "☑ " else "☐ ", color = c.yellow, fontSize = 15.sp)
                                Text(o.label, color = c.text, fontWeight = if (on) FontWeight.SemiBold else FontWeight.Normal, fontSize = 15.sp)
                                if (o.recommended) Text("  recommended", color = c.yellow, fontSize = 11.sp)
                            }
                            o.description?.takeIf { it.isNotBlank() }?.let { Text(it, color = c.faint, fontSize = 13.sp) }
                        }
                    }
                    OutlinedTextField(
                        value = other[qi] ?: "", onValueChange = { other[qi] = it; if (!qq.multi && it.isNotEmpty()) picks.remove(qi) },
                        placeholder = { Text("Other…", color = c.ghost) }, singleLine = false, maxLines = 4,
                        modifier = Modifier.fillMaxWidth(),
                    )
                }
            }
        }
        if (q.pending) {
            val ready = q.questions.indices.all { (picks[it]?.isNotEmpty() == true) || !other[it].isNullOrBlank() }
            Row(Modifier.padding(top = 12.dp).fillMaxWidth(), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                Button(
                    enabled = ready, modifier = Modifier.weight(1f).height(48.dp),
                    colors = ButtonDefaults.buttonColors(containerColor = c.yellow, contentColor = Color.Black),
                    onClick = {
                        a.answer(q.questions.mapIndexed { i, qq ->
                            val parts = (picks[i] ?: emptySet()).toMutableList()
                            other[i]?.takeIf { it.isNotBlank() }?.let { parts += it.trim() }
                            qq.text to parts.joinToString(", ")
                        }.toMap())
                    },
                ) { Text("Submit", fontWeight = FontWeight.SemiBold) }
                TextButton(onClick = { a.decline() }, modifier = Modifier.height(48.dp)) { Text("Decline", color = c.faint) }
            }
        } else {
            Text(q.outcome ?: q.state.lowercase(), color = c.faint, fontSize = 13.sp, modifier = Modifier.padding(top = 4.dp))
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
fun InfoCard(r: RowData.Card, a: CardActions, modifier: Modifier = Modifier) {
    val c = LocalTokenColors.current
    EdgeCard(c.blue, modifier) {
        r.title?.let { Text(it, fontWeight = FontWeight.SemiBold, color = c.text) }
        r.text?.let { Markdown(it, Modifier.padding(top = 4.dp)) }
        if (r.outcome != null) Text(r.outcome, color = c.faint, fontSize = 13.sp, modifier = Modifier.padding(top = 6.dp))
        else if (r.actions.isNotEmpty()) FlowRow(Modifier.padding(top = 10.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            r.actions.forEach { act ->
                if (act.primary) Button(onClick = { a.card(act.key) }) { Text(act.label) }
                else OutlinedButton(onClick = { a.card(act.key) }) { Text(act.label) }
            }
        }
    }
}

/** A tool's command and result, monospace, in a bottom sheet. */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun ToolSheet(t: RowData.Tool, onDismiss: () -> Unit) {
    val c = LocalTokenColors.current
    ModalBottomSheet(onDismissRequest = onDismiss, containerColor = c.card) {
        Column(Modifier.fillMaxWidth().padding(horizontal = 16.dp).padding(bottom = 24.dp).verticalScroll(rememberScrollState())) {
            Text("${t.verb} ${t.subject ?: ""}", fontWeight = FontWeight.SemiBold, color = c.text)
            t.detail?.let { Text(it, color = c.faint, fontSize = 13.sp) }
            t.command?.let {
                Text("command", color = c.faint, fontSize = 11.sp, modifier = Modifier.padding(top = 12.dp))
                SelectionContainer { Text(it, style = MonoStyle, color = c.text, modifier = Modifier.fillMaxWidth().background(c.inset, RoundedCornerShape(6.dp)).padding(8.dp)) }
            }
            Text(t.outcome ?: if (t.running) "running…" else "result", color = c.faint, fontSize = 11.sp, modifier = Modifier.padding(top = 12.dp))
            t.result?.let {
                SelectionContainer {
                    Text(
                        it.take(20_000), style = MonoStyle, color = if (t.error) c.red else c.dim,
                        modifier = Modifier.fillMaxWidth().background(c.inset, RoundedCornerShape(6.dp)).horizontalScroll(rememberScrollState()).padding(8.dp),
                        softWrap = false,
                    )
                }
            }
        }
    }
}
