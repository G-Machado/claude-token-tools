package dev.tokenchat.remote.ui.components

import androidx.compose.foundation.background
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.selection.SelectionContainer
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalClipboardManager
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.AnnotatedString
import androidx.compose.ui.text.LinkAnnotation
import androidx.compose.ui.text.TextLinkStyles
import androidx.compose.ui.text.withLink
import androidx.compose.ui.text.SpanStyle
import androidx.compose.ui.text.buildAnnotatedString
import androidx.compose.ui.text.font.FontStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.withStyle
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import dev.tokenchat.remote.ui.theme.LocalTokenColors
import dev.tokenchat.remote.ui.theme.Mono
import dev.tokenchat.remote.ui.theme.MonoStyle

private sealed interface Block {
    data class Para(val lines: List<String>) : Block
    data class Code(val lang: String, val text: String) : Block
}

private fun blocks(md: String): List<Block> {
    val out = mutableListOf<Block>()
    val para = mutableListOf<String>()
    fun flush() { if (para.isNotEmpty()) { out += Block.Para(para.toList()); para.clear() } }
    val lines = md.replace("\r\n", "\n").split('\n')
    var i = 0
    while (i < lines.size) {
        val l = lines[i]
        if (l.trimStart().startsWith("```")) {
            flush()
            val lang = l.trimStart().removePrefix("```").trim()
            val code = mutableListOf<String>()
            i++
            while (i < lines.size && !lines[i].trimStart().startsWith("```")) { code += lines[i]; i++ }
            out += Block.Code(lang, code.joinToString("\n"))
        } else if (l.isBlank()) flush() else para += l
        i++
    }
    flush()
    return out
}

/** `**bold**`, `*italic*`, `` `code` `` within a line. With [chip], a file path (bare or alone in backticks) shows as
 *  a short "name:line" chip that wraps like a word (no sideways scroll); a tap hands [chip] the full path. */
fun inline(s: String, codeBg: androidx.compose.ui.graphics.Color, chip: ((String) -> Unit)? = null): AnnotatedString = buildAnnotatedString {
    val hits = if (chip == null) emptyMap() else PathChips.find(s).associateBy { it.start }
    fun chipOf(h: PathChips.Hit) = withLink(LinkAnnotation.Clickable("path",
        TextLinkStyles(SpanStyle(fontFamily = Mono, background = codeBg, fontSize = 14.sp))) { chip?.invoke(h.path) }) {
        append("\u2009${h.label}\u2009")
    }
    var i = 0
    while (i < s.length) {
        val hit = hits[i]
        when {
            hit != null -> { chipOf(hit); i += hit.length }
            chip != null && s[i] == '`' && s.indexOf('`', i + 1) > i + 1 &&
                PathChips.find(s.substring(i + 1, s.indexOf('`', i + 1))).singleOrNull()
                    ?.let { it.start == 0 && it.length == s.indexOf('`', i + 1) - i - 1 } == true -> {
                val e = s.indexOf('`', i + 1)
                chipOf(PathChips.find(s.substring(i + 1, e)).single())
                i = e + 1
            }
            s.startsWith("**", i) && s.indexOf("**", i + 2) > i + 2 -> {
                val e = s.indexOf("**", i + 2)
                withStyle(SpanStyle(fontWeight = FontWeight.SemiBold)) { append(s.substring(i + 2, e)) }
                i = e + 2
            }
            s[i] == '`' && s.indexOf('`', i + 1) > i + 1 -> {
                val e = s.indexOf('`', i + 1)
                withStyle(SpanStyle(fontFamily = Mono, background = codeBg, fontSize = 14.sp)) { append(s.substring(i + 1, e)) }
                i = e + 1
            }
            (s[i] == '*' || s[i] == '_') && i + 1 < s.length && s[i + 1] != ' ' && s.indexOf(s[i], i + 1) > i + 1 &&
                (i == 0 || !s[i - 1].isLetterOrDigit()) -> {
                val e = s.indexOf(s[i], i + 1)
                withStyle(SpanStyle(fontStyle = FontStyle.Italic)) { append(s.substring(i + 1, e)) }
                i = e + 1
            }
            else -> { append(s[i]); i++ }
        }
    }
}

/** A small markdown subset: paragraphs, headings, bullets, fenced code (sideways scroll + copy), inline marks. */
@Composable
fun Markdown(text: String, modifier: Modifier = Modifier) {
    val c = LocalTokenColors.current
    val clip = LocalClipboardManager.current
    val ctx = LocalContext.current
    val chip: (String) -> Unit = { p -> clip.setText(AnnotatedString(p)); copied(ctx, p) }
    Column(modifier, verticalArrangement = Arrangement.spacedBy(8.dp)) {
        for (b in blocks(text)) when (b) {
            is Block.Code -> Box(
                Modifier.fillMaxWidth().background(c.card, RoundedCornerShape(8.dp)),
            ) {
                SelectionContainer {
                    Text(
                        b.text, style = MonoStyle, color = c.text,
                        modifier = Modifier.horizontalScroll(rememberScrollState()).padding(start = 12.dp, end = 56.dp, top = 10.dp, bottom = 10.dp),
                        softWrap = false,
                    )
                }
                TextButton(onClick = { clip.setText(AnnotatedString(b.text)) }, modifier = Modifier.align(Alignment.TopEnd)) {
                    Text("copy", fontSize = 12.sp, color = c.faint)
                }
            }
            is Block.Para -> Column(verticalArrangement = Arrangement.spacedBy(2.dp)) {
                for (l in b.lines) {
                    val t = l.trimStart()
                    when {
                        t.startsWith("#") -> {
                            val level = t.takeWhile { it == '#' }.length
                            Text(
                                inline(t.drop(level).trim(), c.card, chip),
                                style = if (level <= 2) MaterialTheme.typography.titleMedium else MaterialTheme.typography.titleSmall,
                                color = c.text, modifier = Modifier.padding(top = 4.dp),
                            )
                        }
                        t.startsWith("- ") || t.startsWith("* ") || t.matches(Regex("^\\d+[.)] .*")) -> Row {
                            val bullet = if (t[0].isDigit()) t.substringBefore(' ') else "•"
                            val indent = (l.length - t.length).coerceAtMost(8)
                            Text(bullet, color = c.faint, modifier = Modifier.padding(start = (indent * 4).dp, end = 8.dp))
                            Text(inline(t.substringAfter(' '), c.card, chip), style = MaterialTheme.typography.bodyLarge, color = c.text)
                        }
                        t.startsWith("> ") -> Text(
                            inline(t.drop(2), c.card, chip), style = MaterialTheme.typography.bodyLarge, color = c.dim,
                            modifier = Modifier.padding(start = 10.dp),
                        )
                        else -> Text(inline(l, c.card, chip), style = MaterialTheme.typography.bodyLarge, color = c.text)
                    }
                }
            }
        }
    }
}
