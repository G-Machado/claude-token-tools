using System.Globalization;

namespace TokenChat.Core;

public enum OrgKind { Manager, Project, Session, Parked, More, Comment, Task }
public enum OrgStatus { Idle, Running, Waiting, Asking, Done, Exited }
public enum OrgAccent { None, Green, Blue, Yellow }

/// <summary>One open tab, as the organogram needs it. Cost is weighted tokens (feed cost.total); CacheLeftMin -1 = unknown.</summary>
public sealed record OrgSession(string Sid, string Title, string Cwd, string? ParentSid = null, bool IsManager = false,
    bool IsMaster = false, bool Live = false, OrgStatus Status = OrgStatus.Idle, double CtxK = 0, int CacheLeftMin = -1,
    double Cost = 0, double Usd = 0);

/// <summary>A parked checkpoint (Sidebar.Parked).</summary>
public sealed record OrgParked(string Project, string Topic, string Cwd, int AgeMin)
{
    public bool Stale => AgeMin > OrgModel.StaleMin;
}

/// <summary>The feed's overall spend_day / spend_7d and constants.day_cap; zero when unknown.</summary>
public sealed record OrgTotals(double SpendDay = 0, double DayCap = 0, double Spend7d = 0);

public sealed class OrgNode
{
    public required OrgKind Kind { get; init; }
    public required string Key { get; init; }
    public required string Title { get; init; }
    public string Sub { get; set; } = "";
    public OrgStatus Status { get; set; }
    public OrgAccent Accent { get; set; }
    /// <summary>Faded: a project with nothing open, a parked strand.</summary>
    public bool Dim { get; init; }
    /// <summary>Depth inside its project column: 0 under the project, 1 a delegate, ...</summary>
    public int Depth { get; init; }
    public OrgSession? Session { get; init; }
    public OrgParked? Parked { get; init; }
    /// <summary>The project folder (Project and More nodes).</summary>
    public string Cwd { get; init; } = "";
    /// <summary>A Task row's board task; null on its "n more" / "nothing queued" row.</summary>
    public QueuedTask? Task { get; init; }
    /// <summary>A Comment row's note.</summary>
    public OrgComment? Comment { get; init; }
    /// <summary>Comments on this card the manager has read: an icon on the card, rows only while it is toggled open.</summary>
    public List<OrgComment> ReadComments { get; } = [];
    /// <summary>A card that takes a comment: the manager, a project, a session with a session id.</summary>
    public bool CanComment { get; init; }
    /// <summary>Waiting on the user here or anywhere below.</summary>
    public bool WaitsBelow { get; set; }
    public List<OrgNode> Children { get; } = [];
}

public sealed record OrgTree(OrgNode? Manager, IReadOnlyList<OrgNode> Projects, OrgTotals Totals)
{
    /// <summary>"day 1.2M / 3.5M · 7d 9.8M"; empty when the feed has no totals.</summary>
    public string Header => Totals.SpendDay <= 0 && Totals.Spend7d <= 0 ? ""
        : "day " + OrgModel.Tokens(Totals.SpendDay) + (Totals.DayCap > 0 ? " / " + OrgModel.Tokens(Totals.DayCap) : "")
          + " · 7d " + OrgModel.Tokens(Totals.Spend7d);
}

/// <summary>The organogram's decisions: who sits where, what colour, what line. Pure, so it can be tested.</summary>
public static class OrgModel
{
    public const int StaleMin = 7 * 24 * 60;
    /// <summary>Parked strands listed under a project; the rest fold into one "+n parked" row.</summary>
    public const int ParkedShown = 3;

    /// <summary>A tab's state as one status. A card that went up to the master is the master's to answer: asking, not
    /// waiting on the user.</summary>
    public static OrgStatus StatusOf(string state, bool waiting, bool asksMaster, string delegateState, bool exited) =>
        exited || state == "exited" ? OrgStatus.Exited
        : asksMaster || delegateState == "asking" ? OrgStatus.Asking
        : waiting ? OrgStatus.Waiting
        : delegateState == "done" ? OrgStatus.Done
        : state == "idle" ? OrgStatus.Idle
        : OrgStatus.Running;

    /// <param name="sessions">Open tabs, in the sidebar's order.</param>
    /// <param name="managerCwd">The manager config's cwd; null when there is no manager.</param>
    /// <param name="inbox">The manager inbox's note count, when known.</param>
    /// <param name="comments">Organogram comments, oldest first (OrgComment.Load).</param>
    /// <param name="expanded">Card keys whose read comments are toggled open.</param>
    public static OrgTree Build(IReadOnlyList<OrgSession> sessions, IEnumerable<OrgParked> parked, OrgTotals totals,
        string? managerCwd = null, int? inbox = null, IEnumerable<OrgComment>? comments = null, IReadOnlySet<string>? expanded = null)
    {
        var bySid = new Dictionary<string, OrgSession>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in sessions) bySid.TryAdd(s.Sid, s);
        var parents = Parents(sessions, bySid);

        // the manager tab is the top node, not a row in a column
        var mgrSession = sessions.FirstOrDefault(s => s.IsManager);
        OrgNode? manager = null;
        if (mgrSession is not null || managerCwd is not null)
        {
            manager = new OrgNode
            {
                Kind = OrgKind.Manager, Key = "M", Title = "manager", CanComment = true, Session = mgrSession, Cwd = mgrSession?.Cwd ?? managerCwd ?? "",
                Status = mgrSession?.Status ?? OrgStatus.Exited,
            };
            manager.Sub = string.Join(" · ", new[] { mgrSession is null ? "not open" : Line(mgrSession), inbox is { } n ? $"inbox {n}" : "" }
                .Where(x => x.Length > 0));
        }

        var columns = new List<OrgNode>();
        var byKey = new Dictionary<string, OrgNode>();
        OrgNode Column(string cwd, string name, bool dim)
        {
            var key = Key(cwd, name);
            if (byKey.TryGetValue(key, out var p)) return p;
            p = new OrgNode { Kind = OrgKind.Project, Key = key, Title = name, Cwd = cwd, Dim = dim, CanComment = true };
            byKey[key] = p;
            columns.Add(p);
            return p;
        }

        var kids = sessions.Where(s => parents.ContainsKey(s.Sid)).ToLookup(s => parents[s.Sid], StringComparer.OrdinalIgnoreCase);
        var bySession = new Dictionary<OrgNode, List<OrgSession>>();
        foreach (var s in sessions)
        {
            if (s.IsManager || parents.ContainsKey(s.Sid)) continue;
            var col = Column(s.Cwd, Name(s.Cwd), false);
            Add(col, s, 0);
        }

        void Add(OrgNode under, OrgSession s, int depth)
        {
            var n = new OrgNode
            {
                Kind = OrgKind.Session, Key = "S:" + s.Sid, Title = s.Title, Session = s, Depth = depth, Status = s.Status,
                CanComment = !s.Sid.StartsWith("tab-", StringComparison.Ordinal), Cwd = s.Cwd,
                Sub = Line(s), WaitsBelow = s.Status == OrgStatus.Waiting,
                Accent = s.Status == OrgStatus.Waiting ? OrgAccent.Yellow : s.IsMaster ? OrgAccent.Blue : OrgAccent.None,
            };
            under.Children.Add(n);
            foreach (var c in kids[s.Sid]) if (!c.IsManager) Add(n, c, depth + 1);
        }

        // parked strands: newest first, a few listed, the rest folded
        // a checkpoint with no cwd joins an open column of its project's name
        string ParkedKey(OrgParked p) => Key(p.Cwd, p.Project) is var k && k.StartsWith("N:", StringComparison.Ordinal)
            && columns.FirstOrDefault(c => string.Equals(c.Title, p.Project, StringComparison.OrdinalIgnoreCase)) is { } named ? named.Key : k;
        var strandsOf = new Dictionary<string, List<OrgParked>>();
        foreach (var g in parked.OrderBy(p => p.AgeMin).GroupBy(ParkedKey))
        {
            var first = g.First();
            var col = byKey.GetValueOrDefault(g.Key) ?? Column(g.FirstOrDefault(p => p.Cwd.Length > 0)?.Cwd ?? "", first.Project, true);
            var list = g.ToList();
            strandsOf[col.Key] = list;
            foreach (var p in list.Take(ParkedShown))
                col.Children.Add(new OrgNode
                {
                    Kind = OrgKind.Parked, Key = "K:" + g.Key + ":" + p.Topic, Title = SessionTitle.Humanise(p.Topic) ?? p.Topic, Parked = p, Dim = true,
                    Sub = Age(p.AgeMin) + (p.Stale ? " · stale" : ""),
                });
            if (list.Count > ParkedShown)
                col.Children.Add(new OrgNode { Kind = OrgKind.More, Key = "R:" + g.Key, Title = $"+{list.Count - ParkedShown} parked", Cwd = first.Cwd, Dim = true });
        }

        foreach (var col in columns)
        {
            var open = All(col).Where(n => n.Kind == OrgKind.Session).ToList();
            var strands = strandsOf.GetValueOrDefault(col.Key) ?? [];
            col.WaitsBelow = open.Any(n => n.WaitsBelow);
            col.Accent = col.WaitsBelow ? OrgAccent.Yellow : OrgAccent.None;
            col.Status = col.WaitsBelow ? OrgStatus.Waiting : open.Any(n => n.Status == OrgStatus.Running) ? OrgStatus.Running : OrgStatus.Idle;
            var parts = new List<string>();
            if (open.Count > 0) parts.Add($"{open.Count} open · {Tokens(open.Sum(n => n.Session!.Cost))}");
            if (strands.Count > 0)
                parts.Add($"{strands.Count} parked" + (strands.Count(p => p.Stale) is > 0 and var st ? $" ({st} stale)" : ""));
            col.Sub = string.Join(" · ", parts);
        }

        // the manager's own project leads, then open projects in tab order, then parked-only ones (OrderBy is stable)
        var mgrKey = manager is { Cwd.Length: > 0 } ? Key(manager.Cwd, Name(manager.Cwd)) : null;
        var ordered = columns.OrderBy(c => c.Key == mgrKey ? 0 : c.Dim ? 2 : 1).ToList();

        Attach(manager, ordered, comments ?? [], expanded);

        if (manager is not null)
        {
            manager.WaitsBelow = manager.Status == OrgStatus.Waiting || ordered.Any(c => c.WaitsBelow);
            manager.Accent = manager.WaitsBelow ? OrgAccent.Yellow : OrgAccent.Green;
        }
        return new OrgTree(manager, ordered, totals);
    }

    /// <summary>Queued board tasks shown under a session card.</summary>
    public const int QueuedShown = 5;

    /// <summary>Rows of queued board tasks right under each session card in <paramref name="open"/>: its project's (the
    /// tab's folder name) first <see cref="QueuedShown"/>, then one "n more" row; one "nothing queued" row when none.</summary>
    public static void Queue(OrgTree tree, IReadOnlySet<string> open, Func<string, IReadOnlyList<QueuedTask>> tasksOf)
    {
        if (open.Count == 0) return;
        foreach (var n in tree.Projects.SelectMany(All).Where(n => n.Kind == OrgKind.Session && open.Contains(n.Key)).ToList())
        {
            var tasks = tasksOf(Name(n.Cwd));
            var rows = tasks.Take(QueuedShown).Select(t => new OrgNode
            {
                Kind = OrgKind.Task, Key = "T:" + n.Key + ":" + t.Id, Title = t.Title, Task = t, Depth = n.Depth + 1, Sub = t.State,
            }).ToList();
            if (tasks.Count > QueuedShown || tasks.Count == 0)
                rows.Add(new OrgNode
                {
                    Kind = OrgKind.Task, Key = "T:" + n.Key + ":more", Depth = n.Depth + 1,
                    Title = tasks.Count == 0 ? "nothing queued" : $"{tasks.Count - QueuedShown} more",
                });
            n.Children.InsertRange(0, rows);
        }
    }

    /// <summary>Each comment onto its card: the session it names, else its project's column, else the manager, so none is
    /// lost when a tab closes. A waiting one is a row under the card; a read one is counted on the card, a row only while
    /// the card is toggled open.</summary>
    static void Attach(OrgNode? manager, List<OrgNode> columns, IEnumerable<OrgComment> comments, IReadOnlySet<string>? expanded)
    {
        // two tabs on one sid are two cards with one key: the first takes the comments
        var cards = new Dictionary<string, OrgNode>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in columns.SelectMany(All).Where(n => n.CanComment)) cards.TryAdd(n.Key, n);
        if (manager is not null) cards[manager.Key] = manager;
        var rows = new Dictionary<OrgNode, int>();
        foreach (var c in comments)
        {
            var card = cards.GetValueOrDefault(c.Target)
                ?? (c.Cwd.Length > 0 || c.Project.Length > 0 ? cards.GetValueOrDefault(Key(c.Cwd, c.Project)) : null)
                ?? columns.FirstOrDefault(p => string.Equals(p.Title, c.Project, StringComparison.OrdinalIgnoreCase))
                ?? manager;
            if (card is null) continue;
            if (c.Read) card.ReadComments.Add(c);
            if (c.Read && expanded?.Contains(card.Key) != true) continue;
            var at = rows.GetValueOrDefault(card);
            card.Children.Insert(at, new OrgNode
            {
                Kind = OrgKind.Comment, Key = "C:" + Path.GetFileName(c.File), Title = c.Text, Comment = c,
                Depth = card.Kind == OrgKind.Session ? card.Depth + 1 : 0, Status = c.Read ? OrgStatus.Done : OrgStatus.Asking,
                Sub = (c.Read ? "read by the manager" : "sent " + c.At.ToString("HH:mm", CultureInfo.InvariantCulture) + " · waiting for the manager"),
            });
            rows[card] = at + 1;
        }
        // a parked-only chip draws no rows: it says what waits on it
        foreach (var p in columns.Where(p => p.Dim && p.Children.Any(k => k.Kind == OrgKind.Comment && !k.Comment!.Read)))
            p.Sub += " · comment sent";
    }

    /// <summary>Each session's parent when that parent is open too; a loop is cut where it closes.</summary>
    static Dictionary<string, string> Parents(IEnumerable<OrgSession> sessions, Dictionary<string, OrgSession> bySid)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in sessions)
            if (s.ParentSid is { Length: > 0 } p && !string.Equals(p, s.Sid, StringComparison.OrdinalIgnoreCase) && bySid.ContainsKey(p))
                map[s.Sid] = bySid[p].Sid;
        foreach (var sid in map.Keys.ToList())
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { sid };
            for (var p = map.GetValueOrDefault(sid); p is not null; p = map.GetValueOrDefault(p))
                if (!seen.Add(p)) { map.Remove(sid); break; }
        }
        return map;
    }

    /// <summary>Depth-first, the node itself first.</summary>
    public static IEnumerable<OrgNode> All(OrgNode n) => n.Children.SelectMany(All).Prepend(n);

    /// <summary>Same folder whatever the case or slashes; a checkpoint with no cwd falls back to its project name.</summary>
    static string Key(string cwd, string name)
    {
        if (cwd.Length > 0)
            try { return SessionGroups.ProjectId(cwd); }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { }
        return "N:" + name.ToUpperInvariant();
    }

    static string Name(string cwd) => cwd.Length == 0 ? "?" : Path.GetFileName(Path.TrimEndingDirectorySeparator(cwd.Replace('/', '\\'))) is { Length: > 0 } n ? n : cwd;

    /// <summary>"ctx 84k · cache 41m · 0.65M": what is known, nothing else.</summary>
    /// <summary>The minimal card's one status line (the desktop organogram beside the docked manager): what picking the
    /// tab needs, in plain words. A project says what waits in it, else how many tabs are open.</summary>
    public static string Brief(OrgNode n) => n.Kind switch
    {
        OrgKind.Session => n.Status switch
        {
            OrgStatus.Waiting => "needs you",
            OrgStatus.Asking => "asking its master",
            OrgStatus.Running => "working",
            OrgStatus.Done => "done",
            OrgStatus.Exited => "closed",
            _ => "idle",
        },
        OrgKind.Project => n.WaitsBelow ? "needs you"
            : All(n).Count(k => k.Kind == OrgKind.Session) is var c and > 0 ? (c == 1 ? "1 tab" : $"{c} tabs") : "",
        _ => n.Sub,
    };

    public static string Line(OrgSession s)
    {
        var parts = new List<string>();
        if (s.Live) parts.Add("live");
        if (s.CtxK > 0) parts.Add(s.CtxK.ToString("0", CultureInfo.InvariantCulture) + "k context");
        // the cache clock only matters when it is about to run out: "cools in 6m", then "cold"
        if (s.Status != OrgStatus.Exited && s.CacheLeftMin is >= 0 and < 10) parts.Add(s.CacheLeftMin == 0 ? "cold" : $"cools in {s.CacheLeftMin}m");
        if (s.Cost > 0) parts.Add(Tokens(s.Cost) + " spent");
        return string.Join(" · ", parts);
    }

    /// <summary>Weighted tokens: 640k, 1.2M.</summary>
    public static string Tokens(double t) =>
        t >= 1e6 ? (t / 1e6).ToString(t >= 1e7 ? "0" : "0.0#", CultureInfo.InvariantCulture) + "M"
        : (t / 1e3).ToString("0", CultureInfo.InvariantCulture) + "k";

    static string Age(int min) => min < 60 ? $"{min}m" : min < 48 * 60 ? $"{min / 60}h" : $"{min / 1440}d";
}

public readonly record struct OrgRect(double X, double Y, double W, double H)
{
    public double Bottom => Y + H;
    public double Right => X + W;
    public bool Overlaps(OrgRect o) => X < o.Right && o.X < Right && Y < o.Bottom && o.Y < Bottom;
}

/// <summary>A connector from a node down to a child, as an elbow polyline.</summary>
public sealed record OrgLine(OrgNode To, IReadOnlyList<(double X, double Y)> Points);

public sealed record OrgPlacement(IReadOnlyList<(OrgNode Node, OrgRect Rect)> Boxes, IReadOnlyList<OrgLine> Lines, double Width,
    double Height, IReadOnlyList<(string Text, double X, double Y)> Labels);

/// <summary>Manager centred on top; the projects with open tabs as columns that wrap into bands to fit the width, a busy
/// project growing down like a file tree; projects with only parked strands as a grid of chips at the bottom.</summary>
public static class OrgLayout
{
    public const double Pad = 24, CardW = 248, ColGap = 28, LevelGap = 40, RowGap = 10, Indent = 18, Spine = 12, ChipH = 44,
        Gutter = 12, LabelH = 26, TaskGap = 2;

    public static double HeightOf(OrgKind k) => k switch
    {
        OrgKind.Task => 22, OrgKind.Parked or OrgKind.More => 30, OrgKind.Session => 52, OrgKind.Comment => 46, _ => 54,
    };

    /// <summary>Columns per band for a width: at least one.</summary>
    public static int PerBand(double maxWidth) =>
        double.IsFinite(maxWidth) ? Math.Max(1, (int)Math.Floor((maxWidth - 2 * Pad + ColGap) / (CardW + ColGap))) : int.MaxValue;

    public static OrgPlacement Place(OrgTree tree, double maxWidth = double.PositiveInfinity)
    {
        var boxes = new List<(OrgNode, OrgRect)>();
        var lines = new List<OrgLine>();
        var labels = new List<(string, double, double)>();
        var open = tree.Projects.Where(p => !p.Dim).ToList();
        var chips = tree.Projects.Where(p => p.Dim).ToList();
        var per = PerBand(maxWidth);
        var cols = Math.Min(per, Math.Max(1, Math.Max(open.Count, chips.Count)));
        static double ColX(int i) => Pad + i * (CardW + ColGap);
        var gridW = cols * CardW + (cols - 1) * ColGap;
        var band0 = Math.Max(1, Math.Min(per, open.Count));
        var band0W = band0 * CardW + (band0 - 1) * ColGap;
        var top = Pad;
        OrgRect? mgr = null;
        if (tree.Manager is { } m)
        {
            mgr = new OrgRect(Pad + (band0W - CardW) / 2, Pad, CardW, HeightOf(OrgKind.Manager));
            boxes.Add((m, mgr.Value));
            top = mgr.Value.Bottom + LevelGap;
            // its comments stack to its right: the bus to the projects runs below them
            var my = mgr.Value.Y;
            var mx0 = mgr.Value.Right + ColGap;
            foreach (var c in m.Children)
            {
                var cr = new OrgRect(mx0, my, CardW, HeightOf(c.Kind));
                boxes.Add((c, cr));
                var mid = mgr.Value.Y + mgr.Value.H / 2;
                var cy = cr.Y + cr.H / 2;
                lines.Add(new OrgLine(c, [(mgr.Value.Right, mid), (mx0 - ColGap / 2, mid), (mx0 - ColGap / 2, cy), (cr.X, cy)]));
                my = cr.Bottom + RowGap;
                top = Math.Max(top, cr.Bottom + LevelGap);
                gridW = Math.Max(gridW, cr.Right - Pad);
            }
        }

        var bottom = mgr?.Bottom ?? Pad;
        var bandTop = top;
        var bandBottom = top;
        for (var i = 0; i < open.Count; i++)
        {
            if (i > 0 && i % per == 0) { bandTop = bandBottom - RowGap + LevelGap; }
            var p = open[i];
            var r = new OrgRect(ColX(i % per), bandTop, CardW, HeightOf(OrgKind.Project));
            boxes.Add((p, r));
            if (mgr is { } mr)
            {
                var midY = top - LevelGap / 2;
                var mx = mr.X + mr.W / 2;
                var px = r.X + r.W / 2;
                // the first band hangs off the manager; later ones off a trunk down the left gutter
                lines.Add(new OrgLine(p, i < per
                    ? [(mx, mr.Bottom), (mx, midY), (px, midY), (px, r.Y)]
                    : [(mx, mr.Bottom), (mx, midY), (Gutter, midY), (Gutter, r.Y - LevelGap / 2), (px, r.Y - LevelGap / 2), (px, r.Y)]));
            }
            var y = r.Bottom + RowGap;
            Rows(p, r);
            bandBottom = Math.Max(bandBottom, y);
            bottom = Math.Max(bottom, y);

            void Rows(OrgNode parent, OrgRect pr)
            {
                foreach (var c in parent.Children)
                {
                    // queued tasks hang right under their card, tight and unlinked
                    if (c.Kind == OrgKind.Task) y -= RowGap - TaskGap;
                    var x = r.X + Indent * (c.Depth + 1);
                    var cr = new OrgRect(x, y, r.Right - x, HeightOf(c.Kind));
                    boxes.Add((c, cr));
                    var sx = pr.X + Spine;
                    var cy = cr.Y + cr.H / 2;
                    if (c.Kind != OrgKind.Task) lines.Add(new OrgLine(c, [(sx, pr.Bottom), (sx, cy), (cr.X, cy)]));
                    y = cr.Bottom + RowGap;
                    Rows(c, cr);
                }
            }
        }

        if (chips.Count > 0)
        {
            var y0 = (open.Count > 0 || mgr is not null ? bottom - RowGap + LevelGap : Pad);
            labels.Add(($"parked only · {chips.Count} project{(chips.Count == 1 ? "" : "s")}", Pad, y0));
            y0 += LabelH;
            for (var i = 0; i < chips.Count; i++)
            {
                var r = new OrgRect(ColX(i % per), y0 + i / per * (ChipH + RowGap), CardW, ChipH);
                boxes.Add((chips[i], r));
                bottom = Math.Max(bottom, r.Bottom + RowGap);
            }
        }
        return new OrgPlacement(boxes, lines, Pad * 2 + gridW, bottom - RowGap + Pad, labels);
    }
}
