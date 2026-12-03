package dev.tokenchat.remote.data

/** The session list's filter: every session row (folded groups included) whose title, project or last reply contains [q]. */
object SessionSearch {
    fun filter(side: List<SideRow>, tabs: List<TabInfo>, q: String): List<SideRow.Session> {
        val needle = q.trim()
        if (needle.isEmpty()) return emptyList()
        val rows = side.filterIsInstance<SideRow.Session>().ifEmpty {
            tabs.map { SideRow.Session(it.id, it.title, it.project, it.color, it.state, 0, false, null) }
        }
        return rows.filter { r ->
            val t = tabs.firstOrNull { it.id == r.tab }
            listOfNotNull(r.name, r.project, t?.title, t?.snippet).any { it.contains(needle, ignoreCase = true) }
        }.distinctBy { it.tab to it.name }.map { it.copy(depth = 0) }
    }
}
