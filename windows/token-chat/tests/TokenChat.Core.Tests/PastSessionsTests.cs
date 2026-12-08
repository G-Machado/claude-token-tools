using TokenChat.Core.Analytics;

namespace TokenChat.Core.Tests;

public class PastSessionsTests
{
    [Fact]
    public void ListsTranscriptsNewestFirstWithTitleAndCwd()
    {
        var root = Directory.CreateTempSubdirectory("past-").FullName;
        try
        {
            var dir = Directory.CreateDirectory(Path.Combine(root, "C--work-proj")).FullName;
            File.WriteAllText(Path.Combine(dir, "aaaa1111.jsonl"),
                """{"type":"user","cwd":"C:/work/proj","message":{"content":"hi"}}""" + "\n" + """{"type":"ai-title","aiTitle":"Fix the build"}""" + "\n");
            File.WriteAllText(Path.Combine(dir, "bbbb2222.jsonl"), """{"type":"user","cwd":"C:/work/proj","message":{"content":"x"}}""" + "\n");
            File.SetLastWriteTimeUtc(Path.Combine(dir, "aaaa1111.jsonl"), DateTime.UtcNow.AddHours(-2));
            var list = PastSessions.Load(root);
            Assert.Equal(["bbbb2222", "aaaa1111"], list.Select(s => s.SessionId));
            Assert.Equal("Fix the build", list[1].Heading);
            Assert.Equal("untitled · bbbb2222", list[0].Heading);
            Assert.All(list, s => Assert.Equal("proj", s.Project));
        }
        finally { Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("BUILD", true)]
    [InlineData("proj", true)]
    [InlineData("aaaa", true)]
    [InlineData("nope", false)]
    public void FilterMatchesTitleProjectOrSidPrefix(string filter, bool hit) =>
        Assert.Equal(hit, new PastSession("p", "aaaa1111", "C:/proj", "proj", "Fix the build", DateTime.UtcNow, 1, 0, 0, 0, false).Matches(filter));
}
