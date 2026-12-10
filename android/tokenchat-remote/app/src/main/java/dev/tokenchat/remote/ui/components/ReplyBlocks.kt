package dev.tokenchat.remote.ui.components

import java.security.MessageDigest

enum class BlockKind { Neutral, YouDo, Ticker, Done, Basis, Warn }

/** A tickable item; [key] is "<section key>/<index>", the same key the desktop's TickStore uses. */
data class ReplyItem(val key: String, val text: String, val checked: Boolean) {
    val actions: List<String> get() = ReplyBlocks.actions(text)
}

data class ReplyBlock(val kind: BlockKind, val title: String, val markdown: String, val key: String, val items: List<ReplyItem>)

/** Twin of TokenChat.Core ReplyBlocks.cs: same headings, kinds and keys, so a tick on one side matches the other.
 *  A section starts at a "#".."####" line or a bold line alone of at most 40 characters not ending in . ! ?
 *  Text before the first heading is an untitled neutral block. Headings inside code fences do not count. */
object ReplyBlocks {
    private val hash = Regex("^#{1,4}\\s+(.+?)\\s*#*$")
    private val bold = Regex("^\\*\\*([^*].*?)\\*\\*\\s*:?$")
    private val warn = Regex("\\b(blocked|warning|warnings|risk|risks|failed|failing|error|errors|broken)\\b")
    private val logged = Regex("\\blogged\\b")
    private val topItem = Regex("^(?:[-*+]|\\d+[.)])\\s+(?:\\[([ xX])\\]\\s+)?(.*)$")
    private val action = Regex("\\b(commit|handoff|restart|reboot)\\b", RegexOption.IGNORE_CASE)

    fun parse(markdown: String): List<ReplyBlock> {
        val blocks = mutableListOf<Pair<String, List<String>>>()
        var title = ""
        var lines = mutableListOf<String>()
        var fenced = false
        fun keep() { if (title.isNotEmpty() || lines.any { it.isNotBlank() }) blocks += title to lines }
        for (raw in markdown.replace("\r\n", "\n").split('\n')) {
            val fence = raw.trimStart().startsWith("```")
            if (!fenced && !fence) {
                val h = headingOf(raw)
                if (h != null) { keep(); title = h; lines = mutableListOf(); continue }
            }
            if (fence) fenced = !fenced
            lines += raw
        }
        keep()
        return blocks.map { (t, l) -> block(t, l) }
    }

    fun headingOf(line: String): String? {
        val t = line.trim()
        hash.find(t)?.let { return clean(it.groupValues[1]) }
        val b = bold.find(t) ?: return null
        val title = b.groupValues[1].trim()
        if (title.isEmpty() || title.length > 40 || title.contains("**")) return null
        if (title.last() in ".!?") return null
        return clean(title)
    }

    private fun clean(s: String) = s.replace("**", "").trim().trimEnd(':').trim()

    fun kindOf(title: String): BlockKind {
        val t = title.lowercase()
        return when {
            t.isEmpty() -> BlockKind.Neutral
            t.startsWith("you do") -> BlockKind.YouDo
            t.startsWith("ticker") -> BlockKind.Ticker
            t.startsWith("basis") -> BlockKind.Basis
            t.startsWith("done") || logged.containsMatchIn(t) -> BlockKind.Done
            warn.containsMatchIn(t) -> BlockKind.Warn
            else -> BlockKind.Neutral
        }
    }

    private fun block(title: String, lines: List<String>): ReplyBlock {
        val raw = lines.joinToString("\n").trim()
        val kind = kindOf(title)
        val key = key(raw)
        val items = mutableListOf<ReplyItem>()
        if (kind == BlockKind.YouDo || kind == BlockKind.Done)
            for (line in lines) {
                if (line.isBlank()) continue
                val m = topItem.find(line)
                if (m != null) items += ReplyItem("$key/${items.size}", m.groupValues[2].trim(), m.groupValues[1] == "x" || m.groupValues[1] == "X")
                else if (items.isNotEmpty()) items[items.lastIndex] = items.last().let { it.copy(text = it.text + " " + line.trim().trimStart('-', '*', '+').trim()) }
            }
        return ReplyBlock(kind, title, raw, key, items)
    }

    /** The first 12 hex digits (upper case) of the SHA-1 of the section's trimmed text. */
    fun key(raw: String): String =
        MessageDigest.getInstance("SHA-1").digest(raw.toByteArray(Charsets.UTF_8)).joinToString("") { "%02X".format(it) }.take(12)

    /** commit, handoff, restart, reboot as whole words, in order, once each. */
    fun actions(text: String): List<String> = action.findAll(text).map { it.value.lowercase() }.distinct().toList()
}

/** File paths (~/..., C:/..., C:\..., /c/...) shown as a short chip: the file name and line. */
object PathChips {
    data class Hit(val start: Int, val length: Int, val path: String, val label: String)

    private val pathRx = Regex("(?<![\\w/~])(?:~/|[A-Za-z]:[\\\\/]|/[a-z]/)[^\\s`'\"<>|*?]+")
    private val lineRx = Regex(":\\d+(?:-\\d+)?$")

    fun find(text: String): List<Hit> = pathRx.findAll(text).mapNotNull { m ->
        val v = m.value.trimEnd('.', ',', ';', ')', ']', '\'', '"', '`')
        if (v.length < 4) return@mapNotNull null
        val line = lineRx.find(v)
        val path = if (line != null) v.substring(0, line.range.first) else v
        val trimmed = path.trimEnd('/', '\\')
        val name = trimmed.substring(trimmed.lastIndexOfAny(charArrayOf('/', '\\')) + 1)
        if (name.isEmpty()) null else Hit(m.range.first, v.length, v, if (line != null) name + line.value else name)
    }.toList()
}
