import sys
p = r'C:\Users\gabri\Documents\claude-token-tools\windows\token-chat\src\TokenChat.App\Sidebar.cs'
s = open(p, encoding='utf-8', newline='').read()

def rep(old, new, count=1):
    global s
    n = s.count(old)
    if n != count:
        sys.exit(f'expected {count} got {n}: {old[:70]!r}')
    s = s.replace(old, new)

# --- SidebarItem: board task line, needs-you, queued/done rows, header queue chip
rep('''    public string DelegateState { get; private set; } = "";

    public event PropertyChangedEventHandler? PropertyChanged;
''', '''    public string DelegateState { get; private set; } = "";

    /// <summary>The manager's tabs.json row for this tab (ManagerHost's merge), or null: its board task, the board's
    /// status and what the manager says it is doing, on line 2; what it needs from the user in yellow below.</summary>
    public WorkerItem? Worker { get; private set; }
    public string TaskLine => Worker is not { } w ? "" : string.Join(" · ", new[] { w.Task, w.Status.Replace('_', ' '), w.Doing }.Where(x => x.Length > 0));
    public bool HasTask => TaskLine.Length > 0;
    public string NeedsUser => Worker?.NeedsUser ?? "";
    public bool HasNeeds => NeedsUser.Length > 0;
    /// <summary>The last row of a project group carries that project's queued board tasks (while its header's chip is
    /// open) and, with "done" on, today's finished ones: the organogram's rows under the tab card that owns the project.</summary>
    public IReadOnlyList<TaskRow> Tasks { get; private set; } = [];
    public bool HasTasks => Tasks.Count > 0;
    /// <summary>A header: how many board tasks are queued for its project, and whether their rows are shown.</summary>
    public int Queued { get; private set; }
    public bool HasQueued => Queued > 0;
    public string QueuedLabel => (QueueOpen ? "▾ " : "▸ ") + Queued + " queued";
    public bool QueueOpen { get; private set; }

    public event PropertyChangedEventHandler? PropertyChanged;
''')
rep('''        bool master = false, string masterSummary = "", string delegateState = "", bool manager = false)
    {
        (Name, Project, ProjectBrush, State, Row, Session, Group) = (name, project, brush, state, row, session, group);''',
'''        bool master = false, string masterSummary = "", string delegateState = "", bool manager = false, WorkerItem? worker = null,
        IReadOnlyList<TaskRow>? tasks = null)
    {
        (Worker, Tasks) = (worker, tasks ?? []);
        (Name, Project, ProjectBrush, State, Row, Session, Group) = (name, project, brush, state, row, session, group);''')
rep('''    internal void SetHeader(string name, Brush? brush, string state, int count, bool folded)
    {
        (Name, ProjectBrush, State, Count, Folded) = (name, brush, state, count, folded);''',
'''    internal void SetHeader(string name, Brush? brush, string state, int count, bool folded, int queued = 0, bool queueOpen = false)
    {
        (Name, ProjectBrush, State, Count, Folded, Queued, QueueOpen) = (name, brush, state, count, folded, queued, queueOpen);''')
rep('''/// <summary>A header row's key: a SessionGroups id, "#name" or "P:" and the project key.</summary>''',
'''/// <summary>A board task under a project's last row: a queued one (plan review, ready, blocked) or one finished today.</summary>
public sealed record TaskRow(string Id, string Title, string State)
{
    public bool Done => State == "completed";
    public string Label => State switch { "plan_review" => "plan review", "completed" => "done today", var x => x.Replace('_', ' ') };
}

/// <summary>A header row's key: a SessionGroups id, "#name" or "P:" and the project key.</summary>''')

# --- Sidebar: queue/done state
rep('''    public ObservableCollection<SidebarItem> Items { get; } = [];
    public UsageHeader Usage { get; } = new();''',
'''    public ObservableCollection<SidebarItem> Items { get; } = [];
    /// <summary>Group ids whose queued board tasks are shown (the header's "n queued" chip); this run only.</summary>
    readonly HashSet<string> _queueOpen = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The list header's "done" toggle: today's finished board tasks under their project's rows.</summary>
    public bool ShowDone { get => _showDone; set { _showDone = value; Schedule(); } }
    bool _showDone;
    public UsageHeader Usage { get; } = new();''')
rep('''            or nameof(SessionTab.HandedFrom) or nameof(SessionTab.DisplayTitle) or nameof(SessionTab.IsManager)) Schedule();''',
'''            or nameof(SessionTab.HandedFrom) or nameof(SessionTab.DisplayTitle) or nameof(SessionTab.IsManager)
            or nameof(SessionTab.Workers)) Schedule();''')
rep('''    public void Toggle(string id)
    {''', '''    public void ToggleQueue(string id)
    {
        if (!_queueOpen.Remove(id)) _queueOpen.Add(id);
        Schedule();
    }

    public void Toggle(string id)
    {''')

# --- Refresh: worker join, queued + done rows on the group's last row
rep('''        bool Root(SessionTab t) => !t.IsManager && (!parents.TryGetValue(t, out var p) || p.IsManager);
        foreach (var g in _tabs.Where(Root).GroupBy(GroupOf))
        {''', '''        bool Root(SessionTab t) => !t.IsManager && (!parents.TryGetValue(t, out var p) || p.IsManager);
        // the manager's words for each worker tab (manager/tabs.json via ManagerHost), keyed by the tab itself
        var workers = new Dictionary<SessionTab, WorkerItem>(ReferenceEqualityComparer.Instance);
        if (_tabs.FirstOrDefault(t => t.IsManager && !t.HandedOff) is { } mgr)
            foreach (var w in mgr.Workers)
                if (w.Tab is { } wt) workers.TryAdd(wt, w);
        var board = _showDone ? BoardQueue.Board() : [];
        foreach (var g in _tabs.Where(Root).GroupBy(GroupOf))
        {''')
rep('''            var count = all.Count;
            want.Add((new GroupKey(g.Key), i => i.SetHeader(name, named ? null : first.ProjectBrush, waits ? "waiting" : "", count, folded)));
            if (folded) continue;
            foreach (var t in g) Emit(t, 0);
''', '''            var count = all.Count;
            // a project group's board tasks: queued ones behind the header's chip, today's finished ones with "done" on
            var project = named ? "" : first.ProjectKey;
            var queued = project.Length > 0 ? BoardQueue.For(project) : [];
            var open = _queueOpen.Contains(g.Key);
            var rows = (open ? queued.Select(q => new TaskRow(q.Id, q.Title, q.State)) : [])
                .Concat(board.Where(b => b.State == "completed" && project.Length > 0 && string.Equals(b.Project, project, StringComparison.OrdinalIgnoreCase))
                    .Select(b => new TaskRow(b.Id, b.Title, b.State))).ToList();
            want.Add((new GroupKey(g.Key), i => i.SetHeader(name, named ? null : first.ProjectBrush, waits ? "waiting" : "", count, folded,
                queued.Count, open)));
            if (folded) continue;
            foreach (var t in g) Emit(t, 0);
            if (rows.Count > 0 && want[^1].Key is SessionTab)
            {
                var (lastKey, lastSet) = want[^1];
                want[^1] = (lastKey, i => { lastSet(i); i.Set(i.Name, i.Project, i.ProjectBrush, i.State, i.Row, i.Session, i.Group, i.Depth,
                    i.Children, i.ChildrenFolded, i.Reported, i.IsMaster, i.MasterSummary, i.DelegateState, i.IsManager, i.Worker, rows); });
            }
''')
rep('''                    t.IsMaster, t.MasterSummary, t.DelegateState, t.IsManager)));''',
'''                    t.IsMaster, t.MasterSummary, t.DelegateState, t.IsManager, workers.GetValueOrDefault(t))));''')
rep('''                var waiting = Yours(t) || (shut && Below(t).Any(Yours));''',
'''                var waiting = Yours(t) || (shut && Below(t).Any(Yours)) || workers.TryGetValue(t, out var wk) && wk.HasNeeds;''')
open(p, 'w', encoding='utf-8', newline='').write(s)
print('ok')
