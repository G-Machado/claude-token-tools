package dev.tokenchat.remote.ui.components

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import dev.tokenchat.remote.TokenChatApp
import dev.tokenchat.remote.data.RowText
import dev.tokenchat.remote.data.SideFigures
import dev.tokenchat.remote.data.SideRow
import dev.tokenchat.remote.ui.theme.LocalTokenColors
import dev.tokenchat.remote.ui.theme.cssColor

/** The status line's colour: yellow needs-you, blue working, else [idle]. */
@Composable
fun statusColor(kind: RowText.Kind, idle: Color): Color {
    val c = LocalTokenColors.current
    return when (kind) { RowText.Kind.Needs -> c.yellow; RowText.Kind.Working -> c.blue; RowText.Kind.Idle -> idle }
}

/**
 * The PC sidebar's figures in the PC's own colours: context bar + size, cache clock (or "cold"), spend,
 * model · effort, plus master / delegate / parked badges. Nothing when the row has no figures.
 */
@Composable
fun FigureLine(f: SideFigures?, master: Boolean, delegate: String?, modifier: Modifier = Modifier) {
    val c = LocalTokenColors.current
    val badges = listOfNotNull("master".takeIf { master }, delegate?.takeIf { it.isNotBlank() }?.let { "delegate $it" }, "parked".takeIf { f?.parked == true })
    if (f == null && badges.isEmpty()) return
    Row(modifier, verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(10.dp)) {
        f?.ctx?.let { ctx ->
            val k = ctx.filter { it.isDigit() || it == '.' }.toFloatOrNull()
            val col = cssColor(f.ctxColor, if ((k ?: 0f) > 150) c.orange else c.blue)
            Row(verticalAlignment = Alignment.CenterVertically) {
                if (k != null) Box(Modifier.width(32.dp).height(4.dp).background(c.track, RoundedCornerShape(2.dp))) {
                    Box(Modifier.fillMaxHeight().fillMaxWidth((k / 300f).coerceIn(0.03f, 1f)).background(col, RoundedCornerShape(2.dp)))
                }
                Text(" $ctx", color = col, fontSize = 12.sp)
            }
        }
        when {
            f?.cold == true -> Text("cold", color = c.ghost, fontSize = 12.sp)
            !f?.clock.isNullOrBlank() -> Text("⏱ ${f!!.clock}", color = cssColor(f.clockColor, c.faint), fontSize = 12.sp)
        }
        f?.spend?.takeIf { it.isNotBlank() }?.let { Text("Σ $it", color = cssColor(f.spendColor, c.faint), fontSize = 12.sp) }
        val me = listOfNotNull(f?.model, f?.effort).joinToString(" · ")
        if (me.isNotEmpty()) Text(me, color = cssColor(f?.effortColor, c.ghost), fontSize = 12.sp, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.weight(1f, fill = false))
        badges.forEach { b ->
            Text(b, color = c.dim, fontSize = 11.sp, maxLines = 1,
                modifier = Modifier.background(c.card, RoundedCornerShape(50)).padding(horizontal = 6.dp, vertical = 1.dp))
        }
    }
}

/**
 * Every open session as a chip under the chat's top bar, in the PC sidebar's order: state dot, title,
 * needs-you count. The current one is highlighted and scrolled into view; a tap switches sessions.
 */
@Composable
fun SessionStrip(app: TokenChatApp, current: Int, onSwitch: (Int) -> Unit) {
    val c = LocalTokenColors.current
    val side by app.store.side.collectAsStateWithLifecycle()
    val tabs by app.store.tabs.collectAsStateWithLifecycle()
    val attention by app.store.attention.collectAsStateWithLifecycle()
    val pending = attention.groupingBy { it.tab }.eachCount()
    val rows = side.filterIsInstance<SideRow.Session>().filter { it.tab != null }.distinctBy { it.tab }
        .ifEmpty { tabs.map { SideRow.Session(it.id, it.title, it.project, it.color, it.state, 0, false, null) } }
    if (rows.size < 2) return
    val list = rememberLazyListState()
    val at = rows.indexOfFirst { it.tab == current }
    LaunchedEffect(current, rows.size) { if (at >= 0) list.animateScrollToItem((at - 1).coerceAtLeast(0)) }
    LazyRow(
        state = list, modifier = Modifier.fillMaxWidth().padding(bottom = 4.dp),
        contentPadding = PaddingValues(horizontal = 12.dp), horizontalArrangement = Arrangement.spacedBy(6.dp),
    ) {
        itemsIndexed(rows, key = { _, r -> r.tab!! }) { _, r ->
            val id = r.tab!!
            val t = tabs.firstOrNull { it.id == id }
            val here = id == current
            val n = pending[id] ?: 0
            val waiting = n > 0 || t?.waiting == true
            Row(
                Modifier.height(34.dp)
                    .background(if (here) c.sel else c.card, RoundedCornerShape(50))
                    .then(if (waiting && !here) Modifier.border(1.dp, c.yellow.copy(alpha = 0.6f), RoundedCornerShape(50)) else Modifier)
                    .clickable(enabled = !here) { onSwitch(id) }
                    .semantics { contentDescription = (if (here) "Current: " else "Switch to ") + (t?.title ?: r.name) + if (waiting) ", needs you" else "" }
                    .padding(start = 10.dp, end = 12.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Stripe(cssColor(r.color, c.faint), Modifier.height(16.dp))
                Spacer(Modifier.width(7.dp))
                StateGlyph(t?.state ?: r.state, waiting, r.row?.cold == true)
                Spacer(Modifier.width(7.dp))
                Text(t?.title ?: r.name, fontSize = 13.sp, color = if (here) c.text else c.dim,
                    fontWeight = if (here) FontWeight.SemiBold else FontWeight.Normal,
                    maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.widthIn(max = 150.dp))
                if (n > 0) Text(" $n", fontSize = 12.sp, color = c.yellow, fontWeight = FontWeight.Bold)
            }
        }
    }
}
