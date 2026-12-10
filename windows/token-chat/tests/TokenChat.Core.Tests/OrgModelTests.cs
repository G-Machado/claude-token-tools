namespace TokenChat.Core.Tests;

public class OrgModelTests
{
    static OrgSession S(string sid, string cwd, string? parent = null, OrgStatus st = OrgStatus.Idle, bool master = false,
        bool manager = false, double cost = 0) => new(sid, sid, cwd, parent, manager, master, false, st, Cost: cost);

    static OrgTree Build(IReadOnlyList<OrgSession> s, IEnumerable<OrgParked>? p = null, string? mgr = null, int? inbox = null) =>
        OrgModel.Build(s, p ?? [], new OrgTotals(), mgr, inbox);

    [Fact]
    public void Brief_is_one_plain_status_per_card()
    {
        var t = Build([S("a", @"C:\P"), S("b", @"C:\P", st: OrgStatus.Running), S("c", @"C:\Q", st: OrgStatus.Waiting)]);
        var p = t.Projects.Single(x => x.Title == "P");
        var q = t.Projects.Single(x => x.Title == "Q");
        Assert.Equal("2 tabs", OrgModel.Brief(p));
        Assert.Equal("needs you", OrgModel.Brief(q));
        Assert.Equal(["idle", "working"], p.Children.Select(OrgModel.Brief));
        Assert.Equal("needs you", OrgModel.Brief(q.Children[0]));
    }

    [Fact]
    public void Same_folder_whatever_case_or_slashes_is_one_column()
    {
        var t = Build([S("a", @"C:\Work\Game"), S("b", "c:/work/game/"), S("c", @"C:\Work\Tools")]);
        Assert.Equal(2, t.Projects.Count);
        Assert.Equal(2, t.Projects[0].Children.Count);
        Assert.Equal("Game", t.Projects[0].Title);
    }

    [Fact]
    public void Delegate_nests_under_its_master_even_from_another_folder()
    {
        var t = Build([S("m", @"C:\Work\Game", master: true), S("d", @"C:\Work\Game-wt", parent: "M")]);
        var col = Assert.Single(t.Projects);
        var m = Assert.Single(col.Children);
        Assert.Equal(OrgAccent.Blue, m.Accent);
        var d = Assert.Single(m.Children);
        Assert.Equal(1, d.Depth);
    }

    [Fact]
    public void A_parent_loop_is_cut()
    {
        var t = Build([S("a", @"C:\W\P", parent: "b"), S("b", @"C:\W\P", parent: "a")]);
        // every session appears exactly once
        var sids = t.Projects.SelectMany(OrgModel.All).Where(n => n.Session is not null).Select(n => n.Session!.Sid).ToList();
        Assert.Equal(["a", "b"], sids.Order());
    }

    [Fact]
    public void Manager_project_leads_and_parked_only_projects_trail()
    {
        var t = Build([S("x", @"C:\W\Alpha"), S("mg", @"C:\W\Mgr", manager: true), S("y", @"C:\W\Mgr")],
            [new OrgParked("Old", "topic", @"C:\W\Old", 30)], mgr: @"C:\W\Mgr", inbox: 4);
        Assert.Equal(["Mgr", "Alpha", "Old"], t.Projects.Select(p => p.Title));
        Assert.True(t.Projects[2].Dim);
        Assert.NotNull(t.Manager);
        Assert.Equal("mg", t.Manager!.Session!.Sid);
        Assert.Contains("inbox 4", t.Manager.Sub);
        // the manager tab is the top node, not a row
        Assert.DoesNotContain(t.Projects.SelectMany(OrgModel.All), n => n.Session?.Sid == "mg");
    }

    [Fact]
    public void Manager_config_without_a_tab_shows_not_open()
    {
        var t = Build([], mgr: @"C:\W\Mgr");
        Assert.Equal(OrgStatus.Exited, t.Manager!.Status);
        Assert.Contains("not open", t.Manager.Sub);
        Assert.Null(Build([]).Manager);
    }

    [Fact]
    public void Waiting_bubbles_to_project_and_manager_asking_does_not()
    {
        var waits = Build([S("mg", @"C:\M", manager: true), S("m", @"C:\P", master: true), S("d", @"C:\P", "m", OrgStatus.Waiting)], mgr: @"C:\M");
        Assert.Equal(OrgAccent.Yellow, waits.Projects.Single(p => p.Title == "P").Accent);
        Assert.Equal(OrgAccent.Yellow, waits.Manager!.Accent);

        var asks = Build([S("mg", @"C:\M", manager: true), S("m", @"C:\P", master: true), S("d", @"C:\P", "m", OrgStatus.Asking)], mgr: @"C:\M");
        Assert.Equal(OrgAccent.None, asks.Projects.Single(p => p.Title == "P").Accent);
        Assert.Equal(OrgAccent.Green, asks.Manager!.Accent);
    }

    [Theory]
    [InlineData("idle", false, false, "", false, OrgStatus.Idle)]
    [InlineData("working", false, false, "", false, OrgStatus.Running)]
    [InlineData("Reading file", false, false, "", false, OrgStatus.Running)]
    [InlineData("idle", true, false, "", false, OrgStatus.Waiting)]
    [InlineData("idle", true, true, "asking", false, OrgStatus.Asking)]
    [InlineData("idle", false, false, "done", false, OrgStatus.Done)]
    [InlineData("working", true, false, "", true, OrgStatus.Exited)]
    public void Status_of_a_tab(string state, bool waiting, bool asksMaster, string ds, bool exited, OrgStatus want) =>
        Assert.Equal(want, OrgModel.StatusOf(state, waiting, asksMaster, ds, exited));

    [Fact]
    public void Parked_counts_per_project_newest_listed_rest_folded()
    {
        var day = 24 * 60;
        var parked = new[]
        {
            new OrgParked("Game", "a", @"C:\W\Game", 10), new OrgParked("Game", "b", @"C:\W\Game", 20 * day),
            new OrgParked("Game", "c", @"C:\W\Game", 5), new OrgParked("Game", "d", @"C:\W\Game", 9 * day),
            new OrgParked("Game", "e", "", 50),
        };
        var t = Build([S("s", @"C:\W\Game", cost: 1_500_000)], parked);
        var col = Assert.Single(t.Projects);
        Assert.False(col.Dim);
        // the one with no cwd matches by name and is not a second column
        Assert.Equal(["C", "A", "E"], col.Children.Where(n => n.Kind == OrgKind.Parked).Select(n => n.Title));
        Assert.Equal("+2 parked", col.Children.Single(n => n.Kind == OrgKind.More).Title);
        Assert.Equal("1 open · 1.5M · 5 parked (2 stale)", col.Sub);
    }

    [Fact]
    public void Line_shows_only_what_is_known()
    {
        Assert.Equal("live · 84k context · 650k spent", OrgModel.Line(new("s", "s", "C:\\", Live: true, CtxK: 84.2, CacheLeftMin: 41, Cost: 650_000)));
        Assert.Equal("cools in 6m", OrgModel.Line(new("s", "s", "C:\\", CacheLeftMin: 6)));
        Assert.Equal("cold", OrgModel.Line(new("s", "s", "C:\\", CacheLeftMin: 0)));
        Assert.Equal("", OrgModel.Line(new("s", "s", "C:\\", Status: OrgStatus.Exited, CacheLeftMin: 10)));
        Assert.Equal("12M", OrgModel.Tokens(12_300_000));
        Assert.Equal("1.25M", OrgModel.Tokens(1_250_000));
    }

    [Fact]
    public void Header_reads_day_against_cap_and_week()
    {
        Assert.Equal("day 1.2M / 3.5M · 7d 9.8M", (Build([]) with { Totals = new(1_200_000, 3_500_000, 9_800_000) }).Header);
        Assert.Equal("", Build([]).Header);
    }

    [Fact]
    public void Layout_never_overlaps_and_centres_the_manager()
    {
        var t = Build([S("mg", @"C:\M", manager: true), S("m", @"C:\A", master: true), S("d1", @"C:\A", "m"), S("d2", @"C:\A", "d1"),
            S("x", @"C:\A"), S("y", @"C:\B")], [new OrgParked("C", "t", @"C:\C", 1)], mgr: @"C:\M");
        var p = OrgLayout.Place(t);
        for (var i = 0; i < p.Boxes.Count; i++)
            for (var j = i + 1; j < p.Boxes.Count; j++)
                Assert.False(p.Boxes[i].Rect.Overlaps(p.Boxes[j].Rect), $"{p.Boxes[i].Node.Key} overlaps {p.Boxes[j].Node.Key}");
        var mgr = p.Boxes.Single(b => b.Node.Kind == OrgKind.Manager).Rect;
        var cols = p.Boxes.Where(b => b.Node.Kind == OrgKind.Project && !b.Node.Dim).Select(b => b.Rect).ToList();
        Assert.Equal((cols.Min(c => c.X) + cols.Max(c => c.Right)) / 2, mgr.X + mgr.W / 2, 3);
        Assert.All(p.Boxes, b => Assert.True(b.Rect.Right <= p.Width && b.Rect.Bottom <= p.Height));
        // one line per box but the manager and the parked-only chips
        Assert.Equal(p.Boxes.Count - 2, p.Lines.Count);
        Assert.Equal(p.Boxes.Select(b => b.Rect), OrgLayout.Place(t).Boxes.Select(b => b.Rect));
    }

    [Fact]
    public void Columns_wrap_to_the_width_and_parked_only_projects_become_chips_below()
    {
        var open = Enumerable.Range(0, 7).Select(i => S("s" + i, @"C:\W\P" + i)).ToList();
        var parked = Enumerable.Range(0, 20).Select(i => new OrgParked("Q" + i, "t", @"C:\W\Q" + i, i)).ToList();
        var t = Build([S("mg", @"C:\M", manager: true), .. open], parked, mgr: @"C:\M");
        var width = 900.0;
        var p = OrgLayout.Place(t, width);
        Assert.Equal(3, OrgLayout.PerBand(width));
        Assert.True(p.Width <= width);
        for (var i = 0; i < p.Boxes.Count; i++)
            for (var j = i + 1; j < p.Boxes.Count; j++)
                Assert.False(p.Boxes[i].Rect.Overlaps(p.Boxes[j].Rect), $"{p.Boxes[i].Node.Key} overlaps {p.Boxes[j].Node.Key}");
        var cols = p.Boxes.Where(b => b.Node.Kind == OrgKind.Project && !b.Node.Dim).Select(b => b.Rect).ToList();
        var chips = p.Boxes.Where(b => b.Node.Dim && b.Node.Kind == OrgKind.Project).Select(b => b.Rect).ToList();
        Assert.Equal(3, cols.Select(c => c.Y).Distinct().Count()); // 7 columns in bands of 3
        Assert.Equal(20, chips.Count);
        Assert.True(chips.Min(c => c.Y) > cols.Max(c => c.Bottom));
        Assert.Contains(p.Labels, l => l.Text == "parked only · 20 projects");
        // a parked-only project's strands are not drawn: the chip stands for them
        Assert.DoesNotContain(p.Boxes, b => b.Node.Kind == OrgKind.Parked && b.Node.Parked!.Project.StartsWith('Q'));
    }

    static OrgComment C(string target, string text, string project = "", string cwd = "", bool read = false, int min = 0) =>
        new($@"C:\M\inbox\{project}.comment-{text}.md", project, target, "", cwd, text, new DateTime(2026, 12, 3, 12, 0, 0).AddMinutes(min), read);

    static OrgTree BuildC(IReadOnlyList<OrgSession> s, IEnumerable<OrgComment> c, IEnumerable<OrgParked>? p = null,
        IReadOnlySet<string>? expanded = null) => OrgModel.Build(s, p ?? [], new OrgTotals(), @"C:\M", null, c, expanded);

    [Fact]
    public void Comment_lands_on_its_session_then_project_by_cwd_then_by_name_then_manager()
    {
        var t = BuildC([S("a", @"C:\W\Game"), S("tab-x", @"C:\W\Game")],
        [
            C("S:a", "on-session", "Game", @"C:\W\Game", min: 1),
            C("S:gone", "by-cwd", "Game", @"c:/w/game/", min: 2),
            C("S:gone", "by-name", "Game", min: 3),
            C("tab-x", "lost", "Nowhere", min: 4),
        ]);
        var col = Assert.Single(t.Projects);
        var a = col.Children.Single(n => n.Key == "S:a");
        Assert.Equal("on-session", Assert.Single(a.Children).Title);
        Assert.Equal(1, a.Children[0].Depth);
        Assert.Equal(OrgStatus.Asking, a.Children[0].Status);
        Assert.Contains("waiting for the manager", a.Children[0].Sub);
        // a project's comments lead its column, oldest first
        Assert.Equal(["by-cwd", "by-name"], col.Children.TakeWhile(n => n.Kind == OrgKind.Comment).Select(n => n.Title));
        Assert.False(col.Children.Single(n => n.Key == "S:tab-x").CanComment);
        Assert.Equal("lost", Assert.Single(t.Manager!.Children).Title);
    }

    [Fact]
    public void Read_comment_is_an_icon_until_its_card_is_expanded()
    {
        var sessions = new[] { S("a", @"C:\W\Game") };
        var comments = new[] { C("S:a", "done-one", read: true) };
        var shut = BuildC(sessions, comments).Projects[0].Children.Single();
        Assert.Single(shut.ReadComments);
        Assert.Empty(shut.Children);

        var open = BuildC(sessions, comments, expanded: new HashSet<string> { "S:a" }).Projects[0].Children.Single();
        var row = Assert.Single(open.Children);
        Assert.Equal(OrgStatus.Done, row.Status);
        Assert.Equal("read by the manager", row.Sub);
    }

    [Fact]
    public void Duplicate_sids_do_not_break_comments()
    {
        var t = BuildC([S("a", @"C:\W\Game"), S("a", @"C:\W\Game")], [C("S:a", "x")]);
        Assert.Single(t.Projects[0].Children.SelectMany(OrgModel.All), n => n.Kind == OrgKind.Comment);
    }

    [Fact]
    public void Manager_comments_stack_right_of_the_manager_without_overlap()
    {
        var t = BuildC([S("mg", @"C:\M", manager: true), S("a", @"C:\A"), S("b", @"C:\B")],
            [C("M", "one"), C("M", "two", min: 1), C("S:a", "three")]);
        var p = OrgLayout.Place(t, 1400);
        var mgr = p.Boxes.Single(b => b.Node.Kind == OrgKind.Manager).Rect;
        var rows = p.Boxes.Where(b => b.Node.Kind == OrgKind.Comment && b.Node.Title is "one" or "two").Select(b => b.Rect).ToList();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.True(r.X >= mgr.Right));
        var cols = p.Boxes.Where(b => b.Node.Kind == OrgKind.Project).Select(b => b.Rect).ToList();
        Assert.True(cols.Min(c => c.Y) > rows.Max(r => r.Bottom));
        for (var i = 0; i < p.Boxes.Count; i++)
            for (var j = i + 1; j < p.Boxes.Count; j++)
                Assert.False(p.Boxes[i].Rect.Overlaps(p.Boxes[j].Rect), $"{p.Boxes[i].Node.Key} overlaps {p.Boxes[j].Node.Key}");
        Assert.All(p.Boxes, b => Assert.True(b.Rect.Right <= p.Width && b.Rect.Bottom <= p.Height));
    }

    [Fact]
    public void Parked_only_chip_says_a_comment_was_sent()
    {
        var t = BuildC([], [C("", "hi", "Q", @"C:\W\Q")], [new OrgParked("Q", "t", @"C:\W\Q", 5)]);
        var chip = Assert.Single(t.Projects);
        Assert.True(chip.Dim);
        Assert.EndsWith(" · comment sent", chip.Sub);
        Assert.DoesNotContain(" · comment sent", BuildC([], [C("", "hi", "Q", @"C:\W\Q", read: true)], [new OrgParked("Q", "t", @"C:\W\Q", 5)]).Projects[0].Sub);
    }
}
