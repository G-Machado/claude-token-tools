using TokenChat.Core.Analytics;

namespace TokenChat.Core.Tests;

public class PokeLogTests
{
    static readonly DateTimeOffset Now = new(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);

    static string Prompt(string pid, DateTimeOffset at) =>
        $$$"""{"type":"user","promptId":"{{{pid}}}","timestamp":"{{{at:O}}}","entrypoint":"cli","cwd":"C:\\work\\proj","message":{"role":"user","content":"go"}}""";

    static string Reply(string id, long write, long read, long output) =>
        $$$"""{"type":"assistant","message":{"id":"{{{id}}}","model":"claude-opus-5-5","usage":{"input_tokens":1,"cache_creation_input_tokens":{{{write}}},"cache_read_input_tokens":{{{read}}},"output_tokens":{{{output}}}}}""" + "}";

    static SessionSummary Session(string sid, params DateTimeOffset[] prompts) =>
        UsageOverview.Parse($"C:\\t\\{sid}.jsonl", sid,
            prompts.SelectMany((at, i) => new[] { Prompt($"p{i}", at), Reply($"m{sid}{i}", 1000, 10_000, 100) }).ToList());

    static string Row(DateTimeOffset at, string sid, string kind) => $"{at.UtcDateTime:yyyy-MM-dd'T'HH:mm:ss}\t{sid[..8]}\t120000\t{kind}\t60\t1\tlanded";

    static PokeLog Log(params string[] rows) => PokeLog.Parse(rows, TimeZoneInfo.Utc);

    [Fact]
    public void JoinsTheCycleJustAfterARowAndSkipsNudgesAndJunk()
    {
        var sid = "abcdef12-0000";
        var log = Log(Row(Now, sid, "renew"), Row(Now.AddHours(1), sid, "park"), Row(Now.AddHours(2), sid, "nudge"), "garbage", "");
        Assert.Equal(3 - 1, log.Count);
        Assert.Equal(PokeKind.Renew, log.KindOf(sid, Now.AddSeconds(4)));
        Assert.Equal(PokeKind.Park, log.KindOf(sid, Now.AddHours(1).AddSeconds(30)));
        Assert.Null(log.KindOf(sid, Now.AddMinutes(10)));           // a person, later
        Assert.Null(log.KindOf(sid, Now.AddHours(2).AddSeconds(5))); // nudges are not cycles of their own
        Assert.Null(log.KindOf("ffffffff-0000", Now.AddSeconds(4))); // another session
        Assert.Null(log.KindOf(sid, null));
    }

    [Fact]
    public void MissingFileIsNoPokes() => Assert.Equal(0, PokeLog.Load(@"C:\no\such\token-poke.log").Count);

    [Fact]
    public void RenewalsLeaveTheBaseAndShortAndParksAreCountedApart()
    {
        // Two typed cycles, then a renewal: without the log it reads three cycles and not short.
        var t0 = Now.AddHours(-5);
        var s = Session("abcdef12-0000", t0, t0.AddMinutes(10), t0.AddMinutes(60));
        var plain = RangeGrades.Measure([s], null, Now, Now, 200);
        Assert.Equal(3, plain.Cycles);
        Assert.Equal(0, plain.Short);

        var log = Log(Row(t0.AddMinutes(60).AddSeconds(-3), s.SessionId, "renew"));
        var f = RangeGrades.Measure([s], null, Now, Now, 200, log);
        Assert.Equal(2, f.Cycles);
        Assert.Equal(1, f.Renewals);
        Assert.Equal(100, f.Short); // its whole (renewal-free) spend stopped at two typed cycles

        // An auto-park as the third cycle: in the base, counted apart, and the session is not short.
        var parked = RangeGrades.Measure([s], null, Now, Now, 200, Log(Row(t0.AddMinutes(60).AddSeconds(-3), s.SessionId, "park")));
        Assert.Equal(3, parked.Cycles);
        Assert.Equal(1, parked.Parks);
        Assert.Equal(0, parked.Short);
        Assert.InRange(parked.ParkShare, 30, 37);
    }
}
