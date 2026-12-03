namespace TokenChat.Core.Tests;

public class OrgCommentTests
{
    static readonly DateTime At = new(2026, 12, 3, 15, 41, 0);

    [Fact]
    public void File_name_slugs_the_text_and_sanitises_the_project()
    {
        Assert.Equal("my-proj-x.comment-fix-the-header-please.20261203-1541.md",
            OrgComment.FileName("my.proj/x", "Fix the  header, please!!", At));
        Assert.Equal("unknown.comment-note.20261203-1541.md", OrgComment.FileName("", "!!!", At));
        Assert.Equal("P.comment-abcdefghijklmnopqrstuvwx.20261203-1541.md", OrgComment.FileName("P", "abcdefghijklmnopqrstuvwxyz", At));
    }

    [Fact]
    public void Format_then_parse_round_trips()
    {
        var text = OrgComment.Format("S:abc", "my tab", @"C:\W\Game", "first line\n  second: with colon\n", At);
        Assert.StartsWith("kind: comment\n", text);
        var c = OrgComment.Parse(@"C:\M\inbox\Game.comment-first-line.20261203-1541.md", text, read: false)!;
        Assert.Equal("Game", c.Project);
        Assert.Equal("S:abc", c.Target);
        Assert.Equal("my tab", c.About);
        Assert.Equal(@"C:\W\Game", c.Cwd);
        Assert.Equal("first line\n  second: with colon", c.Text);
        Assert.Equal(At, c.At);
        Assert.False(c.Read);
        Assert.Null(OrgComment.Parse("x.md", "kind: note\ncomment: hi\n", false));
    }

    [Fact]
    public void Load_reads_inbox_as_waiting_and_recent_done_as_read()
    {
        var inbox = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var now = At;
            OrgComment.Write(inbox, "Game", "S:a", "a", "", "waiting one", now.AddMinutes(-5));
            var done = Path.Combine(inbox, "done");
            Directory.CreateDirectory(done);
            File.WriteAllText(Path.Combine(done, OrgComment.FileName("Game", "read one", now.AddDays(-1))),
                OrgComment.Format("S:a", "a", "", "read one", now.AddDays(-1)));
            File.WriteAllText(Path.Combine(done, OrgComment.FileName("Game", "old one", now.AddDays(-8))),
                OrgComment.Format("S:a", "a", "", "old one", now.AddDays(-8)));
            File.WriteAllText(Path.Combine(inbox, "Game.note.md"), "kind: note\n");

            var list = OrgComment.Load(inbox, now);
            Assert.Equal(["read one", "waiting one"], list.Select(c => c.Text));
            Assert.True(list[0].Read);
            Assert.False(list[1].Read);
            Assert.Empty(OrgComment.Load(Path.Combine(inbox, "missing"), now));
        }
        finally { Directory.Delete(inbox, true); }
    }

    [Fact]
    public void Write_never_overwrites_a_note_in_the_inbox_or_done()
    {
        var inbox = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var a = OrgComment.Write(inbox, "P", "M", "manager", "", "same", At);
            var b = OrgComment.Write(inbox, "P", "M", "manager", "", "same", At);
            Assert.EndsWith("P.comment-same.20261203-1541.md", a);
            Assert.EndsWith("P.comment-same-2.20261203-1541.md", b);
            Directory.CreateDirectory(Path.Combine(inbox, "done"));
            File.Move(a, Path.Combine(inbox, "done", Path.GetFileName(a)));
            var c = OrgComment.Write(inbox, "P", "M", "manager", "", "same", At);
            Assert.EndsWith("P.comment-same-3.20261203-1541.md", c);
        }
        finally { Directory.Delete(inbox, true); }
    }
}
