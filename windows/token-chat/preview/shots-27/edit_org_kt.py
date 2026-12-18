import sys, os
p = r'C:\Users\gabri\Documents\claude-token-tools\android\tokenchat-remote\app\src\main\java\dev\tokenchat\remote\ui\OrgScreen.kt'
L = open(p, encoding='utf-8', newline='').read().split('\n')
# 1-based line numbers from the grep: keep 1..83, OrgScreen 93..(241), BoardTaskRow block, dotOf 327..330; drop the rest
def find(prefix, start=0):
    for i in range(start, len(L)):
        if L[i].startswith(prefix):
            return i
    sys.exit('missing ' + prefix)

i_line = find('/** One line of the list:')
i_orgdoc = find('/** The desktop organogram as a list')
i_orglist_opt = find('@OptIn(ExperimentalLayoutApi::class)', find('private fun BoardTaskRow') )
i_chip = find('/** A parked-only project as a pill')
i_dot = find('private fun dotOf')
i_statusdoc = find('/** Status dot:')
head = L[:i_line]
mid = L[i_orgdoc:i_orglist_opt]        # OrgScreen, ManagerScreen, CountPills, LoadingCards, BoardTaskRow
dot = L[i_dot:i_statusdoc]
s = '\n'.join(head + mid + dot).rstrip() + '\n'
s = s.replace('/** The desktop organogram as a list', '/** The Manager section\'s board task table (the organogram moved into the Sessions rows); was: the desktop organogram as a list', 1)
old = '        OrgList(app, org!!, onOpen, Modifier.padding(pad).fillMaxSize())'
assert s.count(old) == 1
s = s.replace(old, '        TaskList(org!!, Modifier.padding(pad).fillMaxSize())')
s += '''
/** The board's tasks, one two-line row each: open tasks of every project, today's finished ones. */
@Composable
private fun TaskList(org: dev.tokenchat.remote.data.Msg.Org, modifier: Modifier) {
    val c = LocalTokenColors.current
    if (org.tasks.isEmpty()) {
        Column(modifier.padding(32.dp), verticalArrangement = Arrangement.Center, horizontalAlignment = Alignment.CenterHorizontally) {
            Text("No board tasks", fontSize = 15.sp, color = c.dim)
            Spacer(Modifier.height(4.dp))
            Text("Nothing open or finished today. The tabs and their tasks are on Sessions.", fontSize = 12.sp, color = c.faint, textAlign = TextAlign.Center)
        }
        return
    }
    val open = org.tasks.count { it.state != "completed" }
    val yours = org.tasks.count { it.needs.isNotEmpty() }
    LazyColumn(modifier, contentPadding = PaddingValues(12.dp), verticalArrangement = Arrangement.spacedBy(4.dp)) {
        item(key = "tasks-head") {
            Text("Tasks · $open open · ${org.tasks.size - open} done today" + (if (yours > 0) " · $yours need you" else ""),
                fontSize = 12.sp, fontWeight = FontWeight.SemiBold, color = c.faint, modifier = Modifier.padding(start = 4.dp, bottom = 2.dp))
        }
        org.tasks.forEach { t -> item(key = "task:" + t.id) { BoardTaskRow(t, c, Modifier.animateItem()) } }
    }
}
'''
open(p, 'w', encoding='utf-8', newline='').write(s)
print('ok', len(s.split('\n')))
