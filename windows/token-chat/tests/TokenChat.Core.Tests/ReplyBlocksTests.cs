using TokenChat.Core.Transcript;

namespace TokenChat.Core.Tests;

public class ReplyBlocksTests
{
    // Shared with the phone's ReplyBlocksTest.kt: keep the two strings identical.
    const string Reply = """
        **Plan approved, step 1 started.**

        **You do**
        1. Commit the parser when happy
        2. [x] Reboot the phone,
           then reopen the app

        **Ticker**
        - -19 step 1 · -18 waiting

        **Done**
        - [x] `C:/Users/me/src/ReplyBlocks.cs:12` — parser added

        ### Blocked
        CloseRequest edits uncommitted

        **Basis**
        - confirmed by `dotnet test`
        ```
        **not a heading**
        ```
        """;

    [Fact]
    public void SectionsInOrderWithKinds()
    {
        var b = ReplyBlocks.Parse(Reply);
        Assert.Equal([BlockKind.Neutral, BlockKind.YouDo, BlockKind.Ticker, BlockKind.Done, BlockKind.Warn, BlockKind.Basis],
            b.Select(x => x.Kind));
        Assert.Equal(["", "You do", "Ticker", "Done", "Blocked", "Basis"], b.Select(x => x.Title));
        Assert.Contains("**not a heading**", b[^1].Markdown);
    }

    [Fact]
    public void VerdictLineIsNotAHeading()
    {
        Assert.Null(ReplyBlocks.HeadingOf("**Plan approved, step 1 started.**"));
        Assert.Equal("Basis", ReplyBlocks.HeadingOf("**Basis:**"));
        Assert.Equal("You do", ReplyBlocks.HeadingOf("## You do"));
        Assert.Null(ReplyBlocks.HeadingOf("**a** and **b**"));
    }

    [Fact]
    public void YouDoItemsTickAndOfferActions()
    {
        var you = ReplyBlocks.Parse(Reply)[1];
        Assert.Equal(2, you.Items.Count);
        Assert.False(you.Items[0].Checked);
        Assert.True(you.Items[1].Checked);
        Assert.Equal("Reboot the phone, then reopen the app", you.Items[1].Text);
        Assert.Equal(["commit"], you.Items[0].Actions);
        Assert.Equal(["reboot"], you.Items[1].Actions);
        Assert.Equal($"{you.Key}/1", you.Items[1].Key);
    }

    [Fact]
    public void KeyMatchesTheOldDoneKey()
    {
        var done = ReplyBlocks.Parse(Reply).Single(x => x.Kind == BlockKind.Done);
        var old = ReplySections.Parse(Reply)!.Done!;
        Assert.Equal(old.Items[0].Key, done.Items[0].Key);
    }

    [Fact]
    public void KeyIsStable() => Assert.Equal("A9993E364706", ReplyBlocks.Key("abc"));

    [Theory]
    [InlineData("logged to board", BlockKind.Done)]
    [InlineData("Risks", BlockKind.Warn)]
    [InlineData("Next", BlockKind.Neutral)]
    [InlineData("Ticker (3)", BlockKind.Ticker)]
    public void Kinds(string title, BlockKind kind) => Assert.Equal(kind, ReplyBlocks.KindOf(title));

    [Fact]
    public void PathChipsShortenToFileAndLine()
    {
        var hits = PathChips.Find("see `C:/Users/me/src/ReplyBlocks.cs:12`, ~/.claude/CLAUDE.md and /c/x/y.txt. Not a/b.");
        Assert.Equal(["ReplyBlocks.cs:12", "CLAUDE.md", "y.txt"], hits.Select(h => h.Label));
        Assert.Equal("C:/Users/me/src/ReplyBlocks.cs:12", hits[0].Path);
        Assert.Equal("/c/x/y.txt", hits[2].Path);
    }

    [Fact]
    public void BackslashPath()
    {
        var h = Assert.Single(PathChips.Find(@"in C:\Users\me\notes.md:3-9 now"));
        Assert.Equal("notes.md:3-9", h.Label);
    }

    [Fact]
    public void ReplyWithoutHeadingsIsOneNeutralBlock()
    {
        var b = Assert.Single(ReplyBlocks.Parse("just text\n\nmore"));
        Assert.Equal(BlockKind.Neutral, b.Kind);
    }
}
