package dev.tokenchat.remote.data

import java.time.Instant

/** The session row's subtitle pieces: project · last activity · snippet. */
object RowText {
    enum class Kind { Needs, Working, Idle }

    /** A session row's one-line status, most urgent first: cards waiting, waiting, working (its tool step), else the last reply. */
    fun status(state: String?, waiting: Boolean, pending: Int, step: String?, snippet: String?): Pair<Kind, String?> = when {
        pending > 1 -> Kind.Needs to "Needs you · $pending"
        pending == 1 || waiting -> Kind.Needs to "Needs you"
        state == "working" || state == "starting" -> Kind.Working to (step ?: "Thinking…")
        state == "exited" -> Kind.Idle to "Exited"
        else -> Kind.Idle to snippet
    }

    /** "now", "5m", "3h", "2d" since [iso] (the server's round-trip UTC stamp); null when missing or unreadable. */
    fun ago(iso: String?, nowMs: Long): String? {
        val t = iso?.let { runCatching { Instant.parse(it).toEpochMilli() }.getOrNull() } ?: return null
        val s = ((nowMs - t) / 1000).coerceAtLeast(0)
        return when {
            s < 60 -> "now"
            s < 3600 -> "${s / 60}m"
            s < 86400 -> "${s / 3600}h"
            else -> "${s / 86400}d"
        }
    }

    fun subtitle(project: String?, ago: String?, snippet: String?) =
        listOfNotNull(project?.takeIf { it.isNotBlank() }, ago, snippet?.takeIf { it.isNotBlank() }).joinToString(" · ")
}

/**
 * Unread = the PC tab's state changed (a turn ended) after the phone last marked it read. Kept on the phone by session
 * id ([key]); a tab seen for the first time is taken as read, so a fresh install or a new tab is not a wall of dots.
 * Stamps are the server's fixed-width ISO strings, so they compare as text.
 */
object Unread {
    const val KEEP = 200

    fun key(t: TabInfo) = t.sid ?: "tab:${t.id}"

    fun isUnread(t: TabInfo, seen: Map<String, String>): Boolean {
        val last = t.last ?: return false
        if (t.working || t.snippet == null) return false
        val s = seen[key(t)] ?: return false
        return last > s
    }

    /** [seen] plus a read mark for every tab not in it yet; null when nothing is new. */
    fun baseline(seen: Map<String, String>, tabs: List<TabInfo>): Map<String, String>? {
        val add = tabs.filter { it.last != null && key(it) !in seen }
        if (add.isEmpty()) return null
        return trim(seen + add.associate { key(it) to it.last!! })
    }

    fun markRead(seen: Map<String, String>, t: TabInfo): Map<String, String>? {
        val last = t.last ?: return null
        if (seen[key(t)] == last) return null
        return trim(seen + (key(t) to last))
    }

    /** The newest [KEEP] marks: closed sessions' marks age out. */
    fun trim(m: Map<String, String>): Map<String, String> =
        if (m.size <= KEEP) m else m.entries.sortedByDescending { it.value }.take(KEEP).associate { it.key to it.value }
}
