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
            Assert.Equal("x", list[0].Heading);
            Assert.All(list, s => Assert.Equal("proj", s.Project));
        }
        finally { Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData("""{"type":"user","message":{"role":"user","content":"<command-message>unpark</command-message>\n<command-name>/unpark</command-name>\n<command-args>store-capture --handoff</command-args>"}}""", "Store capture")]
    [InlineData("""{"type":"user","message":{"content":"<system-reminder>x</system-reminder>"}}""" + "\n" + """{"type":"user","message":{"content":[{"type":"text","text":"Fix the\nhistory  titles"}]}}""", "Fix the history titles")]
    [InlineData("""{"type":"user","isMeta":true,"message":{"content":"skill body"}}""" + "\n" + """{"type":"user","message":{"content":"<command-name>/park</command-name><command-args></command-args>"}}""", null)]
    [InlineData("""{"type":"user","message":{"content":[{"type":"tool_result","content":"ok"}]}}""", null)]
    public void FirstPromptTitlesUnparkTopicOrTypedText(string jsonl, string? expected) =>
        Assert.Equal(expected, TranscriptIndex.FirstPrompt(new StringReader(jsonl)));

    [Fact]
    public void LongFirstPromptIsClipped()
    {
        var t = TranscriptIndex.FirstPrompt(new StringReader("{\"type\":\"user\",\"message\":{\"content\":\"" + new string('a', 80) + "\"}}"));
        Assert.Equal(SessionTitle.MaxChars + 1, t!.Length);
        Assert.EndsWith("…", t);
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
