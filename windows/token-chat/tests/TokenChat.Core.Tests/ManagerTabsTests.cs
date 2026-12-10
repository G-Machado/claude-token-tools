namespace TokenChat.Core.Tests;

public class ManagerTabsTests
{
    // the shape the manager wrote on 2026-12-04: empty sid, task as a title
    const string Real = """
        {
         "updated": "2026-12-04T14:38:19",
         "rows": [
          { "name": "pancreas-trial-lfs-20", "project": "Pancreas-Trial-LFS", "task": "Branch cleanup", "sid": "",
            "topic": "branch-cleanup", "doing": "running the approved tag/delete commands", "needs_user": "" },
          { "name": "token-chat-c2", "project": "claude-token-tools", "task": "Live tabs panel", "sid": "",
            "topic": "manager-tabs-panel", "doing": "plan approved, building", "needs_user": "approve the commit" },
          { "name": "", "project": "claude-token-tools", "task": "Editor view", "sid": "", "topic": "editor-view",
            "doing": "investigating", "needs_user": "" }
         ]
        }
        """;

    [Fact]
    public void Parses_the_real_file()
    {
        var f = ManagerTabs.Parse(Real)!;
        Assert.Equal(new DateTime(2026, 12, 4, 14, 38, 19), f.Updated);
        Assert.Equal(3, f.Rows.Count);
        Assert.Equal("manager-tabs-panel", f.Rows[1].Topic);
        Assert.Equal("approve the commit", f.Rows[1].NeedsUser);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ \"rows\": [ { \"name\": \"x\"")]
    [InlineData("[1,2]")]
    [InlineData("{ \"updated\": \"x\" }")]
    public void A_bad_or_half_written_file_is_null(string json) => Assert.Null(ManagerTabs.Parse(json));

    [Fact]
    public void Unknown_fields_and_wrong_types_are_ignored()
    {
        var f = ManagerTabs.Parse("""{ "rows": [ { "name": "a", "extra": 1, "doing": 5 }, { }, 3 ] }""")!;
        Assert.Null(f.Updated);
        Assert.Single(f.Rows);
        Assert.Equal("", f.Rows[0].Doing);
    }

    [Fact]
    public void Matches_by_sid_prefix_before_topic()
    {
        var bySid = new LiveTab("8a3587ef-1234-5678", "other", false, "40k");
        var byTopic = new LiveTab("ffffffff-0000", "t", true, "10k");
        var row = new ManagerTabRow("n", "p", "", "8a3587ef", "t", "", "");
        Assert.Same(bySid, ManagerTabs.Match(row, [byTopic, bySid]));
        Assert.Same(byTopic, ManagerTabs.Match(row with { Sid = "" }, [byTopic, bySid]));
        Assert.Null(ManagerTabs.Match(row with { Sid = "short", Topic = "none" }, [byTopic, bySid]));
    }

    [Fact]
    public void Merge_states_and_board_status()
    {
        var f = ManagerTabs.Parse(Real)!;
        var open = new[] { new LiveTab("s1-aaaaaaaa", "branch-cleanup", true, "90k"), new LiveTab("s2-bbbbbbbb", "editor-view", false, "20k") };
        var board = new Dictionary<string, string> { ["manager-tabs-panel"] = "in_progress" };
        var v = ManagerTabs.Merge(f, open, board);
        Assert.Equal(["working", "no tab", "idle"], v.Select(x => x.State));
        Assert.Equal("in_progress", v[1].BoardStatus);
        Assert.Null(v[0].BoardStatus);
    }

    [Fact]
    public void Board_status_by_title_tag_or_owner_and_the_open_task_wins()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "a.json"), """{ "title": "Old @topic:x", "status": "done" }""");
            File.WriteAllText(Path.Combine(dir, "b.json"), """{ "title": "New @topic:x", "status": "in_progress" }""");
            File.WriteAllText(Path.Combine(dir, "c.json"), """{ "title": "No tag", "owner": "topic:y", "status": "plan_review" }""");
            File.WriteAllText(Path.Combine(dir, "d.json"), "{ broken");
            var m = ManagerTabs.BoardStatus(dir);
            Assert.Equal("in_progress", m["x"]);
            Assert.Equal("plan_review", m["y"]);
            Assert.Equal(2, m.Count);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Row_task_id_beats_the_topics_older_task()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "a.json"), """{ "id": "p-27", "owner": "topic:t", "status": "completed" }""");
            File.WriteAllText(Path.Combine(dir, "b.json"), """{ "id": "p-29", "owner": "@d367e178", "status": "in_progress" }""");
            var board = ManagerTabs.BoardStatus(dir);
            var file = new ManagerTabsFile(null, [new ManagerTabRow("w", "p", "p-29", "", "t", "", ""), new ManagerTabRow("v", "p", "", "", "t", "", "")]);
            var v = ManagerTabs.Merge(file, [], board);
            Assert.Equal("in_progress", v[0].BoardStatus);
            Assert.Equal("completed", v[1].BoardStatus);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Board_completed_task_gives_way_to_the_open_one()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "a.json"), """{ "owner": "topic:z", "status": "completed" }""");
            File.WriteAllText(Path.Combine(dir, "b.json"), """{ "owner": "topic:z", "status": "in_progress" }""");
            Assert.Equal("in_progress", ManagerTabs.BoardStatus(dir)["z"]);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Missing_board_is_empty() => Assert.Empty(ManagerTabs.BoardStatus(@"C:\no\such\board"));

    [Theory]
    [InlineData(0, "updated just now")]
    [InlineData(4, "updated 4m ago")]
    [InlineData(75, "updated 1h 15m ago")]
    public void Age_text(int minutes, string expected)
    {
        var u = new DateTime(2026, 12, 4, 12, 0, 0);
        Assert.Equal(expected, ManagerTabs.Age(u, u.AddMinutes(minutes)));
    }
}
