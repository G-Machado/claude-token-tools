namespace TokenChat.Core.Tests;

public class ManagerTabTests
{
    static readonly ManagerConfig Cfg = new(@"C:\Work\ManagerInstance");

    [Fact]
    public void Absent_keys_default_on()
    {
        var c = ManagerConfig.Parse("""{ "cwd": "C:\\Work\\ManagerInstance" }""")!;
        Assert.Equal("/manager", c.Prompt);
        Assert.True(c.Live && c.Wrap && c.Ingest);
        Assert.Equal(10, c.IngestAt);
    }

    [Fact]
    public void Cwd_is_normalised_to_the_full_backslash_form() =>
        Assert.Equal(@"C:\Work\ManagerInstance", ManagerConfig.Parse("""{ "cwd": "C:/Work/ManagerInstance/" }""")!.Cwd);

    [Fact]
    public void Flags_and_prompt_read_from_the_file()
    {
        var c = ManagerConfig.Parse("""{ "cwd": "C:\\M", "prompt": "/boss", "live": false, "wrap": false, "ingestAt": 3 }""")!;
        Assert.Equal("/boss", c.Prompt);
        Assert.False(c.Live);
        Assert.False(c.Wrap);
        Assert.True(c.Ingest);
        Assert.Equal(3, c.IngestAt);
    }

    [Theory]
    [InlineData("""{ "prompt": "/manager" }""")]
    [InlineData("""{ "cwd": "" }""")]
    [InlineData("not json")]
    [InlineData("[]")]
    public void No_cwd_or_bad_json_is_no_manager(string json) => Assert.Null(ManagerConfig.Parse(json));

    [Fact]
    public void Checkpoint_and_inbox_follow_the_folder()
    {
        Assert.Equal("ManagerInstance.manager.md", Cfg.Checkpoint);
        Assert.Equal(@"C:\Work\ManagerInstance\inbox\WRAP-REQUEST.md", Cfg.WrapRequest);
        Assert.Equal("ManagerInstance", new ManagerConfig(@"C:\Work\ManagerInstance\").Project);
    }

    [Fact]
    public void First_prompt_unparks_when_a_checkpoint_exists()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            Assert.Equal("/manager", ManagerTab.FirstPrompt(Cfg, dir));
            File.WriteAllText(Path.Combine(dir, "ManagerInstance.manager.md"), "x");
            Assert.Equal("/unpark manager --handoff", ManagerTab.FirstPrompt(Cfg, dir));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Theory]
    [InlineData(@"C:\Work\ManagerInstance", true)]
    [InlineData(@"c:\work\managerinstance\", true)]
    [InlineData("C:/Work/ManagerInstance", true)]
    [InlineData(@"C:\Work\ManagerInstance2", false)]
    [InlineData(null, false)]
    public void Cwd_match_ignores_case_and_slashes(string? cwd, bool expected) => Assert.Equal(expected, ManagerTab.IsManager(Cfg, cwd));

    [Theory]
    [InlineData(@"C:\Work\ManagerInstance", null, true)]
    [InlineData(@"C:\Work\ManagerInstance", "manager", true)]
    [InlineData(@"C:\Work\ManagerInstance", "Manager", true)]
    [InlineData(@"C:\Work\ManagerInstance", "atlas-docs", false)]
    [InlineData(@"C:\Other", null, false)]
    public void A_worker_unparked_in_the_folder_is_not_the_manager(string cwd, string? topic, bool expected) =>
        Assert.Equal(expected, ManagerTab.IsCandidate(Cfg, cwd, topic));

    [Fact]
    public void Opens_only_when_absent_and_not_closed_by_the_user()
    {
        Assert.True(ManagerTab.NeedsOpen(Cfg, [@"C:\Other", null], false));
        Assert.False(ManagerTab.NeedsOpen(Cfg, [@"c:\work\managerinstance"], false));
        Assert.False(ManagerTab.NeedsOpen(Cfg, [], true));
    }

    [Fact]
    public void Reopen_backs_off_five_minutes()
    {
        var t = new DateTime(2026, 12, 3, 12, 0, 0);
        Assert.True(ManagerTab.ShouldReopen(null, t));
        Assert.False(ManagerTab.ShouldReopen(t, t.AddMinutes(4.9)));
        Assert.True(ManagerTab.ShouldReopen(t, t.AddMinutes(5)));
    }

    [Fact]
    public void Ingest_cools_down_thirty_minutes()
    {
        var t = new DateTime(2026, 12, 3, 12, 0, 0);
        Assert.True(ManagerTab.CanIngest(null, t));
        Assert.False(ManagerTab.CanIngest(t, t.AddMinutes(29)));
        Assert.True(ManagerTab.CanIngest(t, t.AddMinutes(30)));
    }

    [Fact]
    public void A_sent_wrap_request_moves_to_done_stamped()
    {
        Assert.Equal(@"C:\Work\ManagerInstance\inbox\done\WRAP-REQUEST.20261203-120501.md",
            ManagerTab.DoneWrapRequest(Cfg, new DateTime(2026, 12, 3, 12, 5, 1)));
    }

    [Fact]
    public void Inbox_count_skips_the_wrap_request_and_other_files()
    {
        Assert.Equal(2, ManagerTab.InboxCount(["a.md", "B.MD", "WRAP-REQUEST.md", "notes.txt"]));
    }

    [Theory]
    [InlineData(true, 0, true, "/wrap")]
    [InlineData(true, 11, true, "/wrap")]
    [InlineData(false, 11, true, "/ingest")]
    [InlineData(false, 10, true, null)]
    [InlineData(true, 11, false, null)]
    public void Trigger_wraps_first_then_ingests_only_when_idle(bool wrap, int inbox, bool idle, string? expected) =>
        Assert.Equal(expected, ManagerTab.Trigger(Cfg, inbox, wrap, idle));

    [Fact]
    public void A_waiting_comment_ingests_under_the_threshold()
    {
        Assert.Equal("/ingest", ManagerTab.Trigger(Cfg, 1, false, true, comments: 1));
        Assert.Null(ManagerTab.Trigger(Cfg, 1, false, false, comments: 1));
        Assert.Equal("/wrap", ManagerTab.Trigger(Cfg, 1, true, true, comments: 1));
        Assert.Null(ManagerTab.Trigger(Cfg with { Ingest = false }, 1, false, true, comments: 1));
    }

    [Fact]
    public void Comment_count_reads_only_comment_notes()
    {
        Assert.Equal(1, ManagerTab.CommentCount([@"C:\M\inbox\P.comment-x.20261203-1541.md", @"C:\M\inbox\P.note.md",
            @"C:\M\inbox\P.comment-y.txt", @"C:\M\inbox\WRAP-REQUEST.md"]));
        var at = new DateTime(2026, 12, 3, 9, 0, 0);
        Assert.True(ManagerTab.CanIngestComments(null, at));
        Assert.False(ManagerTab.CanIngestComments(at.AddMinutes(-4), at));
        Assert.True(ManagerTab.CanIngestComments(at.AddMinutes(-5), at));
    }

    [Fact]
    public void Flags_off_suppress_their_trigger()
    {
        var off = Cfg with { Wrap = false, Ingest = false };
        Assert.Null(ManagerTab.Trigger(off, 50, true, true));
    }

    [Fact]
    public void Log_appends_raw_lines()
    {
        var f = Path.GetTempFileName();
        try
        {
            ManagerLog.Append("open sid=x", f);
            ManagerLog.Append("reopen sid=y", f);
            var lines = File.ReadAllLines(f);
            Assert.Equal(2, lines.Length);
            Assert.EndsWith("\treopen sid=y", lines[1]);
        }
        finally { File.Delete(f); }
    }

    [Theory]
    [InlineData(84.4, 42, "84k · 42m")]
    [InlineData(0, 5, "? · 5m")]
    [InlineData(120, -1, "120k · ?")]
    [InlineData(0, -1, "")]
    public void Badge_is_context_and_cache(double ctx, int cache, string expected) => Assert.Equal(expected, ManagerTab.Badge(ctx, cache));
}
