using System.Diagnostics;
using TokenChat.Core.Analytics;
using TokenChat.Core.Transcript;
using Xunit.Abstractions;

namespace TokenChat.Core.Tests;

public class TranscriptSearchTests(ITestOutputHelper output)
{
    const string Prompt1 = """{"type":"user","message":{"role":"user","content":"fix the build"}}""";
    const string Reply1 = """{"type":"assistant","message":{"id":"m1","model":"claude-opus-5-5","content":[{"type":"thinking","thinking":"secret plan"},{"type":"text","text":"The Build is fixed."}],"usage":{}}}""";
    const string Tool = """{"type":"user","message":{"content":[{"type":"tool_result","tool_use_id":"t1","content":"build output"}]}}""";
    const string Prompt2 = """{"type":"user","message":{"content":"<command-message>unpark</command-message>\n<command-name>/unpark</command-name>\n<command-args>editor-view</command-args>"}}""";
    const string Meta = """{"type":"user","isMeta":true,"message":{"content":[{"type":"text","text":"skill body build"}]}}""";
    const string Side = """{"type":"assistant","isSidechain":true,"message":{"id":"s1","model":"m","content":[{"type":"text","text":"sidechain build"}]}}""";
    const string Reply2 = """{"type":"assistant","message":{"id":"m2","model":"claude-opus-5-5","content":[{"type":"text","text":"Resumed."}],"usage":{}}}""";

    [Fact]
    public void PromptsAndReplyTextAreEntriesNumberedByTurn()
    {
        var e = TranscriptSearch.Extract([Prompt1, Reply1, Tool, Meta, Side, Prompt2, Reply2]);
        Assert.Equal([
            new SearchEntry(0, false, "fix the build"),
            new SearchEntry(0, true, "The Build is fixed."),
            new SearchEntry(1, false, "/unpark editor-view"),
            new SearchEntry(1, true, "Resumed."),
        ], e);
    }

    /// The fold scrolls to the Nth UserItem, so the index must count prompts exactly as the reader does.
    [Theory, MemberData(nameof(Fixture.All), MemberType = typeof(Fixture))]
    public void TurnsMatchTheReadersPrompts(string fixture)
    {
        var lines = Fixture.Lines(fixture).ToList();
        var users = TranscriptReader.Read(lines).Items.OfType<UserItem>().Select(u => u.Text).ToList();
        var prompts = TranscriptSearch.Extract(lines).Where(x => !x.Assistant).ToList();
        Assert.Equal(users, prompts.Select(p => p.Text));
        Assert.Equal(Enumerable.Range(0, users.Count), prompts.Select(p => p.Turn));
    }

    [Fact]
    public void FindIsCaseInsensitiveAndSkipsToolsThinkingAndSidechains()
    {
        var dir = Directory.CreateTempSubdirectory("tc-search");
        try
        {
            var path = Path.Combine(dir.FullName, "a.jsonl");
            File.WriteAllLines(path, [Prompt1, Reply1, Tool, Meta, Side, Prompt2, Reply2]);
            var s = new TranscriptSearch();
            Assert.Equal(1, s.Build([Tf(path)]));
            var hits = s.Find("BUILD");
            Assert.Equal([(0, false), (0, true)], hits.Select(h => (h.Turn, h.Assistant)));
            Assert.Equal("a", hits[0].SessionId);
            Assert.Empty(s.Find("secret"));
            Assert.Empty(s.Find("build output"));
            Assert.Empty(s.Find("   "));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void RebuildRereadsOnlyChangedFilesAndDropsGoneOnes()
    {
        var dir = Directory.CreateTempSubdirectory("tc-search");
        try
        {
            var a = Path.Combine(dir.FullName, "a.jsonl");
            var b = Path.Combine(dir.FullName, "b.jsonl");
            File.WriteAllLines(a, [Prompt1]);
            File.WriteAllLines(b, [Prompt2]);
            var s = new TranscriptSearch();
            Assert.Equal(2, s.Build([Tf(a), Tf(b)]));
            Assert.Equal(0, s.Build([Tf(a), Tf(b)]));
            File.AppendAllLines(a, [Reply1]);
            Assert.Equal(1, s.Build([Tf(a), Tf(b)]));
            Assert.Single(s.Find("is fixed"));
            Assert.Equal(0, s.Build([Tf(a)]));
            Assert.Equal(1, s.Count);
            Assert.Empty(s.Find("unpark"));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void SnippetCutsAroundTheMatchOnOneLine()
    {
        var text = new string('a', 100) + "\nneedle\n" + new string('b', 100);
        var s = TranscriptSearch.Snippet(text, 101, 6, around: 5);
        Assert.Equal("…aaaa needle bbbb…", s);
    }

    /// Measurement, not a check: set TC_CORPUS_TIMING=1 to time a cold build over ~/.claude/projects.
    [Fact]
    public void ColdBuildOverTheRealCorpus()
    {
        if (Environment.GetEnvironmentVariable("TC_CORPUS_TIMING") != "1") return;
        var files = TranscriptIndex.All(RecentProjects.DefaultRoot);
        var s = new TranscriptSearch();
        var sw = Stopwatch.StartNew();
        s.Build(files);
        var cold = sw.Elapsed;
        sw.Restart();
        s.Build(files);
        var warm = sw.Elapsed;
        sw.Restart();
        var hits = s.Find("transcript", 100000);
        var find = sw.Elapsed;
        output.WriteLine($"files {files.Count} · {files.Sum(f => f.Bytes) / 1e6:F0} MB · cold {cold.TotalMilliseconds:F0} ms · warm {warm.TotalMilliseconds:F0} ms · find {find.TotalMilliseconds:F0} ms ({hits.Count} hits)");
        // the real oracle for turn numbering: every transcript's prompts as the reader draws them
        var off = files.AsParallel().Where(f =>
        {
            var lines = TranscriptReader.Lines(f.Path, f.Bytes).ToList();
            var users = TranscriptReader.Read(lines).Items.OfType<UserItem>().Select(u => u.Text);
            return !users.SequenceEqual(TranscriptSearch.Extract(lines).Where(x => !x.Assistant).Select(x => x.Text));
        }).Select(f => f.Path).ToList();
        foreach (var p in off) output.WriteLine("turns differ: " + p);
        Assert.Empty(off);
        Assert.NotEmpty(hits);
    }

    static TranscriptFile Tf(string path)
    {
        var f = new FileInfo(path);
        return new TranscriptFile(path, Path.GetFileNameWithoutExtension(path), null, null, f.LastWriteTimeUtc, f.Length);
    }
}
