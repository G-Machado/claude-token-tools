package dev.tokenchat.remote.ui.components

import android.content.Context
import android.widget.Toast
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.IntrinsicSize
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Checkbox
import androidx.compose.material3.CheckboxDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import dev.tokenchat.remote.ui.theme.LocalTokenColors
import dev.tokenchat.remote.ui.theme.TokenColors

/** Sends a one-tap reply: the item it came from (to pick the tab it names) and the word. Null where no chat is open. */
val LocalReply = staticCompositionLocalOf<((item: String, word: String) -> Unit)?> { null }

/** You do / Done ticks, kept per item key (section hash + place), the same keys as the desktop's TickStore. */
private object Ticks {
    private fun p(ctx: Context) = ctx.getSharedPreferences("tokenchat.ticks", Context.MODE_PRIVATE)
    fun get(ctx: Context, key: String, default: Boolean) = p(ctx).getBoolean(key, default)
    fun set(ctx: Context, key: String, v: Boolean) = p(ctx).edit().putBoolean(key, v).apply()
}

/** Section colours from the theme the PC sends, so light and dark both follow it: edge = the accent, ground = its tint. */
private fun edgeOf(c: TokenColors, k: BlockKind): Color = when (k) {
    BlockKind.YouDo -> c.yellow; BlockKind.Ticker -> c.blue; BlockKind.Done -> c.green; BlockKind.Warn -> c.red
    BlockKind.Basis -> c.faint; BlockKind.Neutral -> Color.Transparent
}

private fun groundOf(c: TokenColors, k: BlockKind): Color = when (k) {
    BlockKind.YouDo -> c.yellowTint; BlockKind.Ticker -> c.blueTint; BlockKind.Done -> c.greenTint; BlockKind.Warn -> c.diffDel
    BlockKind.Basis -> c.card; BlockKind.Neutral -> Color.Transparent
}

const val FoldLines = 8

/** The first [n] non-blank lines of [md], with an open code fence closed; null when there is nothing to cut. */
internal fun foldHead(md: String, n: Int = FoldLines): String? {
    val lines = md.replace("\r\n", "\n").split('\n')
    var seen = 0
    var cut = -1
    for ((i, l) in lines.withIndex()) if (l.isNotBlank() && ++seen == n) { cut = i; break }
    if (cut < 0 || lines.drop(cut + 1).none { it.isNotBlank() }) return null
    val head = lines.take(cut + 1)
    val fences = head.count { it.trimStart().startsWith("```") }
    return head.joinToString("\n") + if (fences % 2 == 1) "\n```" else ""
}

/** An assistant reply: sections as coloured cards, You do / Done items as ticks with reply chips, Basis folded, and
 *  past [FoldLines] lines folded behind "more" once the reply is finished. */
@Composable
fun Reply(text: String, streaming: Boolean, foldKey: Any, modifier: Modifier = Modifier) {
    val c = LocalTokenColors.current
    var open by rememberSaveable(foldKey) { mutableStateOf(false) }
    val head = remember(text, streaming) { if (streaming) null else foldHead(text) }
    val shown = if (open || head == null) text else head
    val blocks = remember(shown) { ReplyBlocks.parse(shown) }
    Column(modifier, verticalArrangement = Arrangement.spacedBy(8.dp)) {
        for (b in blocks) Section(b, c)
        if (streaming) Text("▍", color = c.faint)
        if (head != null) {
            val more = text.split('\n').count { it.isNotBlank() } - FoldLines
            Text(if (open) "less" else "more ($more lines)", color = c.blue, fontSize = 14.sp, fontWeight = FontWeight.Medium,
                modifier = Modifier.clickable { open = !open }.padding(vertical = 4.dp))
        }
    }
}

@Composable
private fun Section(b: ReplyBlock, c: TokenColors) {
    if (b.kind == BlockKind.Neutral) {
        Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
            if (b.title.isNotEmpty()) Text(b.title, fontWeight = FontWeight.SemiBold, color = c.text, style = MaterialTheme.typography.titleSmall)
            if (b.markdown.isNotEmpty()) Markdown(b.markdown)
        }
        return
    }
    val edge = edgeOf(c, b.kind)
    val shape = RoundedCornerShape(10.dp)
    var basisOpen by rememberSaveable(b.key) { mutableStateOf(false) }
    Row(Modifier.fillMaxWidth().height(IntrinsicSize.Min).background(groundOf(c, b.kind), shape)) {
        Box(Modifier.width(3.dp).fillMaxHeight().background(edge, RoundedCornerShape(topStart = 10.dp, bottomStart = 10.dp)))
        Column(Modifier.padding(start = 10.dp, end = 10.dp, top = 8.dp, bottom = 8.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
            if (b.kind == BlockKind.Basis) {
                val refs = b.markdown.split('\n').count { it.trimStart().let { t -> t.startsWith("- ") || t.startsWith("* ") } }
                Text("${b.title} · $refs refs ${if (basisOpen) "▾" else "▸"}", color = c.dim, fontWeight = FontWeight.SemiBold, fontSize = 14.sp,
                    modifier = Modifier.fillMaxWidth().clickable { basisOpen = !basisOpen })
                if (basisOpen) Markdown(b.markdown)
                return@Column
            }
            Text(b.title, color = edge, fontWeight = FontWeight.SemiBold, fontSize = 14.sp)
            if (b.items.isEmpty()) Markdown(b.markdown)
            else b.items.forEach { Item(it, b.kind == BlockKind.YouDo, c) }
        }
    }
}

@OptIn(ExperimentalLayoutApi::class)
@Composable
private fun Item(item: ReplyItem, actions: Boolean, c: TokenColors) {
    val ctx = LocalContext.current
    val reply = LocalReply.current
    var ticked by remember(item.key) { mutableStateOf(Ticks.get(ctx, item.key, item.checked)) }
    var confirm by remember { mutableStateOf<String?>(null) }
    fun send(word: String) {
        reply?.invoke(item.text, word)
        if (!ticked) { ticked = true; Ticks.set(ctx, item.key, true) }
    }
    Row {
        Checkbox(ticked, onCheckedChange = { ticked = it; Ticks.set(ctx, item.key, it) }, modifier = Modifier.size(36.dp),
            colors = CheckboxDefaults.colors(checkedColor = c.green, uncheckedColor = c.faint))
        Column(Modifier.padding(top = 6.dp)) {
            Markdown(item.text)
            val words = if (actions && reply != null) item.actions else emptyList()
            if (words.isNotEmpty()) FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp), modifier = Modifier.padding(top = 4.dp)) {
                words.forEach { w ->
                    Text(w, color = c.text, fontSize = 13.sp, fontWeight = FontWeight.Medium,
                        modifier = Modifier.background(c.sel, RoundedCornerShape(50))
                            .clickable { if (w == "reboot") confirm = w else send(w) }.padding(horizontal = 12.dp, vertical = 6.dp))
                }
            }
        }
    }
    confirm?.let { w ->
        AlertDialog(onDismissRequest = { confirm = null },
            title = { Text("Send \"$w\"?") }, text = { Text(item.text) },
            confirmButton = { TextButton(onClick = { confirm = null; send(w) }) { Text("Send") } },
            dismissButton = { TextButton(onClick = { confirm = null }) { Text("Cancel") } })
    }
}

/** A toast after a path chip copies. */
internal fun copied(ctx: Context, path: String) = Toast.makeText(ctx, "Copied $path", Toast.LENGTH_SHORT).show()
