using TokenChat.Core.Protocol;
using TokenChat.Core.Transcript;

namespace TokenChat.Core.Tests;

public class TranscriptReaderTests
{
    static IEnumerable<TranscriptItem> Flat(IEnumerable<TranscriptItem> items) =>
        items.SelectMany(i => i is ToolGroupItem g ? g.Children.AsEnumerable() : [i]);

    static List<TranscriptItem> Live(string fixture)
    {
        var p = new TranscriptProjector();
        foreach (var line in Fixture.Lines(fixture)) { p.Apply(EventParser.Parse(line)); p.Flush(); }
        return Flat(p.Items).ToList();
    }

    static List<TranscriptItem> Read(IEnumerable<string> lines) => Flat(TranscriptReader.Read(lines).Items).ToList();

    /// The live stream of a session is the oracle. Its whole assistant and user records have the transcript's shape
    /// (the transcript fixtures are cut to usage fields: the repo is public), so read back they must show the same
    /// replies and tool calls the streamed deltas did.
    [Theory, MemberData(nameof(Fixture.All), MemberType = typeof(Fixture))]
    public void TranscriptShowsWhatTheLiveStreamShowed(string fixture)
    {
        var live = Live(fixture);
        var records = Fixture.Lines(fixture).Where(l => l.StartsWith("""{"type":"assistant""", StringComparison.Ordinal)
            || l.StartsWith("""{"type":"user""", StringComparison.Ordinal));
        var read = Read(records);
        Assert.Equal(live.OfType<AssistantTextItem>().Select(a => a.Text.Trim()), read.OfType<AssistantTextItem>().Select(a => a.Text.Trim()));
        Assert.Equal(live.OfType<ToolUseItem>().Select(t => (t.ToolName, t.ToolUseId, t.Outcome, t.IsError)),
            read.OfType<ToolUseItem>().Select(t => (t.ToolName, t.ToolUseId, t.Outcome, t.IsError)));
        Assert.NotEmpty(read.OfType<AssistantTextItem>());
        Assert.Empty(read.OfType<TurnItem>());
    }

    const string Prompt = """{"type":"user","message":{"role":"user","content":"fix the build"}}""";
    const string Reply = """{"type":"assistant","message":{"id":"m1","model":"claude-opus-5-5","content":[{"type":"text","text":"Fixed."}],"usage":{}}}""";

    [Fact]
    public void PromptsAndRepliesBecomeRows()
    {
        var items = Read([Prompt, Reply]);
        Assert.Equal("fix the build", Assert.IsType<UserItem>(items[0]).Text);
        Assert.Equal("Fixed.", Assert.IsType<AssistantTextItem>(items[1]).Text);
        Assert.False(((AssistantTextItem)items[1]).IsStreaming);
    }

    [Fact]
    public void SlashCommandShowsAsTyped()
    {
        var items = Read(["""{"type":"user","message":{"content":"<command-message>unpark</command-message>\n<command-name>/unpark</command-name>\n<command-args>editor-view --handoff</command-args>"}}"""]);
        Assert.Equal("/unpark editor-view --handoff", Assert.IsType<UserItem>(Assert.Single(items)).Text);
    }

    [Fact]
    public void MetaSidechainUnknownAndBrokenLinesAreSkipped()
    {
        var items = Read([
            """{"type":"user","isMeta":true,"message":{"content":[{"type":"text","text":"skill body"}]}}""",
            """{"type":"user","isSidechain":true,"message":{"content":"subagent prompt"}}""",
            """{"type":"api-request-blob","blob":"x"}""",
            """{"type":"attachment"}""",
            """{"type":"user","message":{"content":"cut sho""",
            Prompt,
        ]);
        Assert.Equal("fix the build", Assert.IsType<UserItem>(Assert.Single(items)).Text);
    }

    [Fact]
    public void PeerMessageAndCompactBecomeNotes()
    {
        var items = Read([
            """{"type":"user","isMeta":true,"origin":{"kind":"peer"},"message":{"content":"Another Claude session sent a message"}}""",
            """{"type":"system","subtype":"compact_boundary","compactMetadata":{"trigger":"manual","preTokens":150000}}""",
            """{"type":"user","isCompactSummary":true,"message":{"content":"This session is being continued..."}}""",
        ]);
        Assert.Collection(items,
            i => Assert.Equal(NoteKind.Info, Assert.IsType<NoteItem>(i).Kind),
            i => Assert.Equal(NoteKind.Compact, Assert.IsType<NoteItem>(i).Kind),
            i => Assert.Equal("Compact summary", Assert.IsType<NoteItem>(i).Text));
    }

    [Fact]
    public void ToolWithoutResultIsInterrupted()
    {
        var items = Read([Prompt,
            """{"type":"assistant","message":{"id":"m1","content":[{"type":"tool_use","id":"t1","name":"Edit","input":{"file_path":"a.cs","old_string":"a","new_string":"b"}}],"usage":{}}}""",
            Prompt]);
        Assert.True(Assert.Single(items.OfType<ToolUseItem>()).IsInterrupted);
        Assert.Equal(2, items.OfType<UserItem>().Count());
    }

    [Fact]
    public void LinesStopAtTheByteLimit()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, Prompt + "\n" + Reply + "\n");
            Assert.Equal([Prompt], TranscriptReader.Lines(path, Prompt.Length + 1).ToList());
            Assert.Equal(2, TranscriptReader.Lines(path).Count());
        }
        finally { File.Delete(path); }
    }
}
