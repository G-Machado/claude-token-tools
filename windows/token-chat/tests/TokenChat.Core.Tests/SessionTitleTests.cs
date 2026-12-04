namespace TokenChat.Core.Tests;

public class SessionTitleTests
{
    [Fact]
    public void Chain_takes_the_best_source_first()
    {
        Assert.Equal("Mine", SessionTitle.Pick("Mine", "Board", "Haiku", "topic-x", "Proj"));
        Assert.Equal("Board", SessionTitle.Pick(null, "Board", "Haiku", "topic-x", "Proj"));
        Assert.Equal("Haiku", SessionTitle.Pick(" ", null, "Haiku", "topic-x", "Proj"));
        Assert.Equal("Topic x", SessionTitle.Pick(null, null, null, "topic-x", "Proj"));
        Assert.Equal("Proj", SessionTitle.Pick(null, null, null, null, "Proj"));
    }

    [Theory]
    [InlineData("tokenchat-polish", "Tokenchat polish")]
    [InlineData("release-2.0.22", "Release 2.0.22")]
    [InlineData("hos_docs", "Hos docs")]
    public void Topic_reads_as_words(string topic, string want) => Assert.Equal(want, SessionTitle.Humanise(topic));

    [Fact]
    public void Board_title_keeps_the_part_before_the_colon_and_clips()
    {
        Assert.Equal("TokenChat names", SessionTitle.ShortBoardTitle("TokenChat names: one human title per tab, shared by the UI"));
        Assert.Equal("Fix: x", SessionTitle.ShortBoardTitle("Fix: x"));
        Assert.True(SessionTitle.ShortBoardTitle(new string('a', 80)).Length <= SessionTitle.MaxChars + 1);
    }

    [Fact]
    public void Board_matches_a_dispatched_topic_or_a_claimed_sid_and_skips_done_tasks()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "a.json"), """{"title":"Stable 2.0.22 build: ship it","status":"in_progress","owner":"topic:release-2.0.22"}""");
            File.WriteAllText(Path.Combine(dir, "b.json"), """{"title":"Pen swipe","status":"plan_review","owner":"07e8fa65-df0a-4a58-9375-00ee90ddfde2"}""");
            File.WriteAllText(Path.Combine(dir, "c.json"), """{"title":"Old","status":"done","owner":"topic:old"}""");
            File.WriteAllText(Path.Combine(dir, "d.json"), "not json");
            Assert.Equal("Stable 2.0.22 build", SessionTitle.Board("release-2.0.22", null, dir));
            Assert.Equal("Pen swipe", SessionTitle.Board(null, "07e8fa65-df0a-4a58-9375-00ee90ddfde2", dir));
            Assert.Null(SessionTitle.Board("old", null, dir));
            Assert.Null(SessionTitle.Board("nope", "12345678-0000", dir));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Shared_file_has_one_clean_row_per_session()
    {
        var text = SessionTitle.Format([new("sid1", "proj-4f", "Proj", "A\ttitle")]);
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.StartsWith("#", lines[0]);
        Assert.Equal("sid1\tproj-4f\tProj\tA title", lines[1]);
    }
}
