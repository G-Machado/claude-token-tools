import sys, os, re
base = r'C:\Users\gabri\Documents\claude-token-tools\windows\token-chat\src\TokenChat.App' + os.sep

def edit(name, pairs):
    p = base + name
    s = open(p, encoding='utf-8', newline='').read()
    for old, new in pairs:
        n = s.count(old)
        if n != 1:
            sys.exit(f'{name}: expected 1 got {n}: {old[:80]!r}')
        s = s.replace(old, new)
    open(p, 'w', encoding='utf-8', newline='').write(s)
    return s

edit('RemoteServer.cs', [
('''        if (Side is null || c.Org is null) return;
        var (tree, tabs) = Side.Org(c.Org, liveOnly: true, queued: c.Peek); // the phone shows live tabs only, as the desktop does
        JsonObject Node(OrgNode n) => new()
        {
            ["key"] = n.Key, ["kind"] = n.Kind.ToString().ToLowerInvariant(), ["title"] = n.Title, ["sub"] = n.Sub,
            ["status"] = n.Status.ToString().ToLowerInvariant(), ["accent"] = n.Accent.ToString().ToLowerInvariant(),
            ["dim"] = n.Dim, ["depth"] = n.Depth, ["canComment"] = n.CanComment, ["read"] = n.ReadComments.Count,
            ["expanded"] = c.Org.Contains(n.Key), ["waits"] = n.WaitsBelow,
            ["tab"] = n.Session is { } s && tabs.TryGetValue(s.Sid, out var t) ? TabId(t) : null,
            ["at"] = n.Comment?.At.ToString("HH:mm"), ["text"] = n.Comment?.Text, ["state"] = n.Task?.State,
            ["queued"] = c.Peek.Contains(n.Key),
            ["children"] = new JsonArray([.. n.Children.Select(k => (JsonNode)Node(k))]),
        };
        var msg = new JsonObject
        {
            ["type"] = "org", ["header"] = tree.Header,
            ["manager"] = tree.Manager is { } m ? Node(m) : null,
            ["projects"] = new JsonArray([.. tree.Projects.Select(p => (JsonNode)Node(p))]),
            // the task table above the organogram (BoardQueue.Board): open tasks of every project, today's finished ones''',
'''        if (Side is null || c.Org is null) return;
        // the organogram moved into the sidebar rows (SideRows: task line, needs, queued and done tasks per project); the
        // Manager section keeps the manager card (for its chat) and the board's task table. "projects" stays, empty.
        JsonObject? manager = Side.Manager() is var (mt, _, _, needs) ? new JsonObject
        {
            ["key"] = "manager", ["kind"] = "manager", ["title"] = mt.DisplayTitle, ["sub"] = "",
            ["status"] = needs ? "waiting" : mt.State == "working" ? "running" : mt.Exited ? "exited" : "idle",
            ["accent"] = needs ? "yellow" : "green", ["tab"] = TabId(mt), ["children"] = new JsonArray(),
        } : null;
        var msg = new JsonObject
        {
            ["type"] = "org", ["header"] = "",
            ["manager"] = manager,
            ["projects"] = new JsonArray(),
            // the Manager section's task table (BoardQueue.Board): open tasks of every project, today's finished ones'''),
('''                list.Add(new JsonObject { ["h"] = true, ["name"] = it.Name, ["color"] = Hex(it.ProjectBrush), ["count"] = it.Count,
                                          ["folded"] = it.Folded, ["state"] = it.State });
                continue;''',
'''                // a project group's board tasks: queued ones and today's finished ones; the app folds them under the group
                var queued = it.Named ? [] : BoardQueue.For(it.Name);
                var done = it.Named ? [] : BoardQueue.Board().Where(b => b.State == "completed" && string.Equals(b.Project, it.Name, StringComparison.OrdinalIgnoreCase));
                static JsonNode Brief(string id, string title, string state) => new JsonObject { ["id"] = id, ["title"] = title, ["state"] = state };
                list.Add(new JsonObject { ["h"] = true, ["name"] = it.Name, ["color"] = Hex(it.ProjectBrush), ["count"] = it.Count,
                                          ["folded"] = it.Folded, ["state"] = it.State,
                                          ["queued"] = new JsonArray([.. queued.Select(q => Brief(q.Id, q.Title, q.State))]),
                                          ["done"] = new JsonArray([.. done.Select(b => Brief(b.Id, b.Title, b.State))]) });
                continue;'''),
('''                ["reported"] = it.Reported, ["children"] = it.HasChildren ? it.ChildLabel : null, ["unity"] = it.UnityRoot,
            };''',
'''                ["reported"] = it.Reported, ["children"] = it.HasChildren ? it.ChildLabel : null, ["unity"] = it.UnityRoot,
                // the manager's words for a worker tab (tabs.json): board task · status · doing, and what it needs from you
                ["task"] = it.HasTask ? it.TaskLine : null, ["needs"] = it.HasNeeds ? it.NeedsUser : null,
            };'''),
])

# Sidebar.Org / Comment: the organogram's inputs, unused now
p = base + 'Sidebar.cs'
s = open(p, encoding='utf-8', newline='').read()
start = s.index('    /// <summary>The organogram\'s inputs:')
end = s.rindex('}')  # class end
s = s[:start].rstrip() + '\n}\n'
open(p, 'w', encoding='utf-8', newline='').write(s)
print('ok')
