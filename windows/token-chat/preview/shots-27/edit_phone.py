import sys, os
base = r'C:\Users\gabri\Documents\claude-token-tools\android\tokenchat-remote\app\src\main\java\dev\tokenchat\remote' + os.sep

def edit(name, pairs):
    p = base + name
    s = open(p, encoding='utf-8', newline='').read()
    for old, new in pairs:
        n = s.count(old)
        if n != 1:
            sys.exit(f'{name}: expected 1 got {n}: {old[:80]!r}')
        s = s.replace(old, new)
    open(p, 'w', encoding='utf-8', newline='').write(s)

edit(r'data\Protocol.kt', [
('''sealed interface SideRow {
    data class Header(val name: String, val color: String?, val count: Int, val folded: Boolean, val state: String?) : SideRow''',
'''/** A board task under a project group: a queued one (plan_review | ready | blocked) or one finished today (completed). */
data class TaskBrief(val id: String, val title: String, val state: String)

sealed interface SideRow {
    /** [queued] the project's queued board tasks, [done] today's finished ones (the PC's organogram rows, now in the list). */
    data class Header(val name: String, val color: String?, val count: Int, val folded: Boolean, val state: String?,
        val queued: List<TaskBrief> = emptyList(), val done: List<TaskBrief> = emptyList()) : SideRow'''),
('''        val master: Boolean = false, val delegate: String? = null,
    ) : SideRow''',
'''        val master: Boolean = false, val delegate: String? = null,
        /** The manager's words for a worker tab (tabs.json): "task · status · doing", and what it needs from the user. */
        val task: String? = null, val needs: String? = null,
    ) : SideRow'''),
('''            if (o.bool("h")) Header(o.str("name") ?: "", o.str("color"), o.int("count") ?: 0, o.bool("folded"), o.str("state"))''',
'''            if (o.bool("h")) Header(o.str("name") ?: "", o.str("color"), o.int("count") ?: 0, o.bool("folded"), o.str("state"),
                o.objs("queued").map(::brief), o.objs("done").map(::brief))'''),
('''                o.bool("master"), o.str("delegate"),
            )
    }''',
'''                o.bool("master"), o.str("delegate"), o.str("task"), o.str("needs"),
            )

        private fun brief(o: JsonObject) = TaskBrief(o.str("id") ?: "", o.str("title") ?: "", o.str("state") ?: "")
    }'''),
])

edit(r'ui\SessionsScreen.kt', [
# manager row on top + done toggle
('''                item { SectionLabel("Sessions", c.faint) }
                if (side.isNotEmpty()) {
                    var header: String? = null
                    side.forEach { row ->
                        when (row) {
                            is SideRow.Header -> {
                                header = row.name
                                val name = row.name
                                item(key = "h$name") {
                                    GroupHeader(row, name in folded) { if (name in folded) folded.remove(name) else folded.add(name) }
                                }
                            }
                            is SideRow.Session -> {
                                val h = header
                                if (h == null || h !in folded) item(key = "s${row.tab}-${row.name}-${row.depth}") {
                                    val t = tabs.firstOrNull { it.id == row.tab }
                                    SessionRow(row, t, t != null && Unread.isUnread(t, seen), now, rowActions, pending[row.tab] ?: 0)
                                }
                            }
                        }
                    }''',
'''                // the manager on top of the list (the organogram's top card): a tap opens the Manager section
                manager?.let { m -> item(key = "manager") { ManagerRow(m, onOrg) } }
                item(key = "sessions-label") {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Box(Modifier.weight(1f)) { SectionLabel("Sessions", c.faint) }
                        Text(if (showDone) "✓ done today" else "done today", color = if (showDone) c.dim else c.faint, fontSize = 12.sp,
                            modifier = Modifier.clickable { showDone = !showDone }.padding(start = 12.dp, end = 20.dp, top = 16.dp, bottom = 6.dp))
                    }
                }
                if (side.isNotEmpty()) {
                    var header: SideRow.Header? = null
                    // a group's board tasks go after its last row: queued ones behind the header's chip, finished ones with "done today"
                    fun flush(h: SideRow.Header?) {
                        if (h == null || h.name in folded) return
                        val rows = (if (h.name in queueOpen) h.queued else emptyList()) + (if (showDone) h.done else emptyList())
                        rows.forEach { t -> item(key = "bt${h.name}-${t.id}") { BoardTaskLine(t) } }
                    }
                    side.forEach { row ->
                        when (row) {
                            is SideRow.Header -> {
                                flush(header)
                                header = row
                                val name = row.name
                                item(key = "h$name") {
                                    GroupHeader(row, name in folded, name in queueOpen,
                                        onQueue = { if (name in queueOpen) queueOpen.remove(name) else queueOpen.add(name) }) {
                                        if (name in folded) folded.remove(name) else folded.add(name)
                                    }
                                }
                            }
                            is SideRow.Session -> {
                                val h = header?.name
                                if (h == null || h !in folded) item(key = "s${row.tab}-${row.name}-${row.depth}") {
                                    val t = tabs.firstOrNull { it.id == row.tab }
                                    SessionRow(row, t, t != null && Unread.isUnread(t, seen), now, rowActions, pending[row.tab] ?: 0)
                                }
                            }
                        }
                    }
                    flush(header)'''),
('''    val folded = rememberSaveable(''',
'''    val manager by store.manager.collectAsStateWithLifecycle()
    var showDone by rememberSaveable { mutableStateOf(false) }
    val queueOpen = rememberSaveable(saver = androidx.compose.runtime.saveable.listSaver<MutableList<String>, String>({ it.toList() }, { it.toMutableStateList() })) {
        mutableStateListOf<String>()
    }
    val folded = rememberSaveable('''),
# header chip
('''private fun GroupHeader(h: SideRow.Header, folded: Boolean, onToggle: () -> Unit) {
    val c = LocalTokenColors.current
    Row(Modifier.fillMaxWidth().clickable(onClick = onToggle).padding(horizontal = 20.dp, vertical = 10.dp), verticalAlignment = Alignment.CenterVertically) {
        Text(if (folded) "▸" else "▾", color = c.faint, modifier = Modifier.width(16.dp))
        Stripe(cssColor(h.color, c.faint), Modifier.height(14.dp))
        Spacer(Modifier.width(8.dp))
        Text(h.name, color = c.dim, fontWeight = FontWeight.SemiBold, fontSize = 14.sp, modifier = Modifier.weight(1f))
        if (h.count > 0) Text("${h.count}", color = c.faint, fontSize = 12.sp)
    }
}''',
'''private fun GroupHeader(h: SideRow.Header, folded: Boolean, queueOpen: Boolean = false, onQueue: () -> Unit = {}, onToggle: () -> Unit) {
    val c = LocalTokenColors.current
    Row(Modifier.fillMaxWidth().clickable(onClick = onToggle).padding(horizontal = 20.dp, vertical = 10.dp), verticalAlignment = Alignment.CenterVertically) {
        Text(if (folded) "▸" else "▾", color = c.faint, modifier = Modifier.width(16.dp))
        Stripe(cssColor(h.color, c.faint), Modifier.height(14.dp))
        Spacer(Modifier.width(8.dp))
        Text(h.name, color = c.dim, fontWeight = FontWeight.SemiBold, fontSize = 14.sp, modifier = Modifier.weight(1f))
        // the project's queued board tasks: a tap lists them after the group's last row
        if (h.queued.isNotEmpty()) Text("${if (queueOpen) "▾" else "▸"} ${h.queued.size} queued", color = c.dim, fontSize = 12.sp,
            modifier = Modifier.clip(RoundedCornerShape(50)).background(c.track).clickable(onClick = onQueue)
                .padding(horizontal = 8.dp, vertical = 2.dp))
        if (h.count > 0) Text("  ${h.count}", color = c.faint, fontSize = 12.sp)
    }
}

/** The manager pinned on top of Sessions: state dot, title, context and cache; yellow while it needs you. */
@Composable
private fun ManagerRow(m: dev.tokenchat.remote.data.ManagerInfo, onOpen: () -> Unit) {
    val c = LocalTokenColors.current
    val tone = if (m.needs) c.yellow else when (m.state) { "working" -> c.blue; "exited" -> c.faint; else -> c.green }
    Row(Modifier.fillMaxWidth().clickable(onClick = onOpen).background(if (m.needs) c.yellow.copy(alpha = .12f) else androidx.compose.ui.graphics.Color.Transparent)
        .padding(horizontal = 20.dp, vertical = 12.dp), verticalAlignment = Alignment.CenterVertically) {
        Box(Modifier.size(9.dp).background(tone, RoundedCornerShape(50)))
        Spacer(Modifier.width(12.dp))
        Text("Manager", color = c.text, fontSize = 16.sp, fontWeight = FontWeight.SemiBold)
        Text(if (m.needs) "  needs you" else "  ${m.state}", color = if (m.needs) c.yellow else c.faint, fontSize = 13.sp, modifier = Modifier.weight(1f))
        if (m.badge.isNotEmpty()) Text(m.badge, color = c.faint, fontSize = 12.sp)
    }
}

/** A board task under its project's rows: a dot coloured by state and the title; struck through once finished today. */
@Composable
private fun BoardTaskLine(t: dev.tokenchat.remote.data.TaskBrief) {
    val c = LocalTokenColors.current
    val done = t.state == "completed"
    val tone = when (t.state) { "plan_review" -> c.orange; "ready" -> c.green; "completed" -> c.blue; else -> c.faint }
    Row(Modifier.fillMaxWidth().padding(start = 48.dp, end = 20.dp, top = 3.dp, bottom = 3.dp), verticalAlignment = Alignment.CenterVertically) {
        Box(Modifier.size(6.dp).background(tone, RoundedCornerShape(50)))
        Spacer(Modifier.width(8.dp))
        Text(t.title, color = if (done) c.faint else c.dim, fontSize = 13.sp, maxLines = 1, overflow = TextOverflow.Ellipsis,
            textDecoration = if (done) androidx.compose.ui.text.style.TextDecoration.LineThrough else null)
    }
}'''),
# session row: task + needs lines
('''                dev.tokenchat.remote.ui.components.FigureLine(s.row, s.master, s.delegate, Modifier.padding(start = 20.dp, top = 5.dp))''',
'''                s.task?.let { Text(it, color = c.dim, fontSize = 12.sp, maxLines = 1, overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.padding(start = 20.dp, top = 3.dp)) }
                s.needs?.let { Text("needs you: $it", color = c.yellow, fontSize = 12.sp, fontWeight = FontWeight.SemiBold, maxLines = 2,
                    overflow = TextOverflow.Ellipsis, modifier = Modifier.padding(start = 20.dp, top = 2.dp)) }
                dev.tokenchat.remote.ui.components.FigureLine(s.row, s.master, s.delegate, Modifier.padding(start = 20.dp, top = 5.dp))'''),
])
print('ok')
