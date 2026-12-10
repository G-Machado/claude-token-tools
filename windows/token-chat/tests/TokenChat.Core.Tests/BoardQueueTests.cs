namespace TokenChat.Core.Tests;

public class BoardQueueTests
{
    static string Board(params (string Id, string Json)[] tasks)
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        foreach (var (id, json) in tasks) File.WriteAllText(Path.Combine(dir, id + ".json"), json);
        return dir;
    }

    [Fact]
    public void Queued_is_ready_blocked_and_plan_review_of_the_project_in_order()
    {
        var dir = Board(
            ("p-1", """{ "id": "p-1", "project": "P", "title": "done one", "status": "completed", "created": "2026-12-01 10:00", "blocked_by": [] }"""),
            ("p-2", """{ "id": "p-2", "project": "P", "title": "after a missing one", "status": "pending", "created": "2026-12-01 09:00", "blocked_by": ["p-9"] }"""),
            ("p-3", """{ "id": "p-3", "project": "P", "title": "after done @topic:x here", "status": "pending", "created": "2026-12-02 10:00", "blocked_by": ["p-1"] }"""),
            ("p-4", """{ "id": "p-4", "project": "P", "title": "review me", "status": "plan_review", "created": "2026-12-03 10:00" }"""),
            ("p-5", """{ "id": "p-5", "project": "P", "title": "working", "status": "in_progress", "created": "2026-12-01 08:00" }"""),
            ("q-1", """{ "id": "q-1", "project": "Q", "title": "other project", "status": "pending", "created": "2026-12-01 08:00" }"""),
            ("bad", "{ broken"));
        try
        {
            var q = BoardQueue.For("p", dir);
            Assert.Equal(["p-4", "p-3", "p-2"], q.Select(t => t.Id));
            Assert.Equal(["plan_review", "ready", "blocked"], q.Select(t => t.State));
            Assert.Equal("after done here", q[1].Title);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void All_is_every_project_open_tasks_and_today_finished_in_order()
    {
        var dir = Board(
            ("p-1", """{ "id": "p-1", "project": "P", "title": "done today", "status": "completed", "updated": "2026-12-10 09:00" }"""),
            ("p-2", """{ "id": "p-2", "project": "P", "title": "done yesterday", "status": "completed", "updated": "2026-12-09 23:00" }"""),
            ("p-3", """{ "id": "p-3", "project": "P", "title": "blocked", "status": "pending", "updated": "2026-12-10 08:00", "blocked_by": ["p-1", "p-9"] }"""),
            ("p-4", """{ "id": "p-4", "project": "P", "title": "review me", "status": "plan_review", "updated": "2026-12-10 07:00" }"""),
            ("q-1", """{ "id": "q-1", "project": "Q", "title": "working @topic:w", "status": "in_progress", "owner": "topic:w", "updated": "2026-12-10 06:00" }"""),
            ("q-2", """{ "id": "q-2", "project": "Q", "title": "no updated", "status": "pending", "created": "2026-12-08 10:00" }"""),
            ("q-3", """{ "id": "q-3", "project": "Q", "title": "gone", "status": "cancelled", "updated": "2026-12-10 10:00" }"""));
        try
        {
            var all = BoardQueue.All(dir, new DateTime(2026, 12, 10, 12, 0, 0));
            Assert.Equal(["p-4", "q-1", "q-2", "p-3", "p-1"], all.Select(t => t.Id));
            Assert.Equal("approve plan", all[0].NeedsUser);
            Assert.Equal("", all[1].NeedsUser);
            Assert.Equal("w", all[1].Owner);
            Assert.Equal("working", all[1].Title);
            Assert.Equal("2026-12-08 10:00", all[2].Updated);
            Assert.Equal(["p-9"], all[3].BlockedBy);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Theory]
    [InlineData("2026-12-10 11:58", "2m")]
    [InlineData("2026-12-10 09:00", "3h")]
    [InlineData("2026-12-08 12:00", "2d")]
    [InlineData("junk", "")]
    public void Age_is_short(string stamp, string expected) =>
        Assert.Equal(expected, BoardQueue.Age(stamp, new DateTime(2026, 12, 10, 12, 0, 0)));

    [Fact]
    public void Missing_board_is_no_tasks() => Assert.Empty(BoardQueue.Read(@"C:\no\such\board"));

    [Theory]
    [InlineData("Fix it @topic:abc", "Fix it")]
    [InlineData("Fix (@topic:abc) now", "Fix () now")]
    [InlineData("plain", "plain")]
    public void Plain_drops_the_topic_tag(string title, string expected) => Assert.Equal(expected, BoardQueue.Plain(title));

    static QueuedTask T(int i) => new("t-" + i, "proj", "task " + i, "ready", "");

    [Fact]
    public void Open_session_card_gets_five_rows_and_n_more_under_it_before_its_delegates()
    {
        var t = OrgModel.Build([new OrgSession("a", "a", @"C:\x\proj"), new OrgSession("b", "b", @"C:\x\proj", ParentSid: "a")], [], new OrgTotals());
        OrgModel.Queue(t, new HashSet<string> { "S:a" }, p => p == "proj" ? [.. Enumerable.Range(1, 7).Select(T)] : []);
        var a = t.Projects[0].Children[0];
        Assert.Equal(["task 1", "task 2", "task 3", "task 4", "task 5", "2 more", "b"], a.Children.Select(c => c.Title));
        Assert.All(a.Children.Take(6), c => Assert.Equal(OrgKind.Task, c.Kind));
        Assert.Null(a.Children[5].Task);
        Assert.Equal(a.Depth + 1, a.Children[0].Depth);

        // rows sit tight under the card, without connector lines; the delegate keeps its line
        var p = OrgLayout.Place(t);
        var card = p.Boxes.Single(b => b.Node == a).Rect;
        var first = p.Boxes.Single(b => b.Node == a.Children[0]).Rect;
        Assert.Equal(card.Bottom + OrgLayout.TaskGap, first.Y);
        Assert.DoesNotContain(p.Lines, l => l.To.Kind == OrgKind.Task);
        Assert.Contains(p.Lines, l => l.To.Title == "b");
    }

    [Fact]
    public void Open_card_with_nothing_queued_says_so_and_closed_cards_get_nothing()
    {
        var t = OrgModel.Build([new OrgSession("a", "a", @"C:\x\proj"), new OrgSession("c", "c", @"C:\x\proj")], [], new OrgTotals());
        OrgModel.Queue(t, new HashSet<string> { "S:a" }, _ => []);
        Assert.Equal(["nothing queued"], t.Projects[0].Children[0].Children.Select(c => c.Title));
        Assert.Empty(t.Projects[0].Children[1].Children);
    }
}
