using System.Text.Json.Nodes;
using TokenChat.Core;

namespace TokenChat.Core.Tests;

public class AutoSwapTests
{
    static readonly DateTimeOffset T0 = new(2026, 12, 4, 15, 0, 0, TimeSpan.Zero);
    static readonly DateTimeOffset Never = DateTimeOffset.MinValue;
    static readonly AutoSwapSettings On = new();

    static JsonObject Limits(double active, double spare, string spareStatus = "ok") => JsonNode.Parse($$"""
        {"accounts":[{"n":1,"active":1,"status":"ok","five_hour_pct":{{active}}},
                     {"n":2,"active":0,"status":"{{spareStatus}}","five_hour_pct":{{spare}}}]}
        """)!.AsObject();

    [Fact]
    public void UnderThresholdDoesNothing() =>
        Assert.Equal(AutoSwapKind.None, new AutoSwap().Decide(Limits(94, 10), null, On, 0, false, T0, Never).Kind);

    [Fact]
    public void SwitchesAtThresholdWhenAllIdle()
    {
        var d = new AutoSwap().Decide(Limits(95, 10), null, On, 0, false, T0, Never);
        Assert.Equal((AutoSwapKind.Switch, "1", "2"), (d.Kind, d.From, d.To));
    }

    [Fact]
    public void LivePctBeatsStaleCswap()
    {
        var d = new AutoSwap().Decide(Limits(80, 10), 96, On, 0, false, T0, Never);
        Assert.Equal(AutoSwapKind.Switch, d.Kind);
        Assert.Equal(96, d.Pct);
    }

    [Fact]
    public void NoSpareIsToldOnce()
    {
        var s = new AutoSwap();
        Assert.Equal(AutoSwapKind.NoSpare, s.Decide(Limits(96, 85), null, On, 0, false, T0, Never).Kind);
        Assert.Equal(AutoSwapKind.None, s.Decide(Limits(96, 85), null, On, 0, false, T0.AddMinutes(1), Never).Kind);
        Assert.Equal(AutoSwapKind.NoSpare, new AutoSwap().Decide(Limits(96, 10, "relogin_required"), null, On, 0, false, T0, Never).Kind);
    }

    [Fact]
    public void OncePerWindowAndRearmsAfterReset()
    {
        var s = new AutoSwap();
        Assert.Equal(AutoSwapKind.Switch, s.Decide(Limits(96, 10), null, On, 0, false, T0, Never).Kind);
        // say the switch did not take and account 1 still reads active, long after the cooldown
        Assert.Equal(AutoSwapKind.None, s.Decide(Limits(97, 10), null, On, 0, false, T0.AddHours(1), Never).Kind);
        // its window resets (pct falls under 85), then it climbs again
        s.Decide(Limits(5, 10), null, On, 0, false, T0.AddHours(2), Never);
        Assert.Equal(AutoSwapKind.Switch, s.Decide(Limits(95, 10), null, On, 0, false, T0.AddHours(6), Never).Kind);
    }

    [Fact]
    public void CooldownAfterAnyManualSwitch() =>
        Assert.Equal(AutoSwapKind.None, new AutoSwap().Decide(Limits(96, 10), null, On, 0, false, T0, T0.AddMinutes(-3)).Kind);

    [Fact]
    public void FailedSwitchRetriesAfterCooldown()
    {
        var s = new AutoSwap();
        s.Decide(Limits(96, 10), null, On, 0, false, T0, Never);
        s.Failed("1");
        Assert.Equal(AutoSwapKind.None, s.Decide(Limits(96, 10), null, On, 0, false, T0.AddMinutes(5), Never).Kind);
        Assert.Equal(AutoSwapKind.Switch, s.Decide(Limits(96, 10), null, On, 0, false, T0.AddMinutes(11), Never).Kind);
    }

    [Fact]
    public void WaitsWhileTabsWorkUntilForcedAtTurnEnd()
    {
        var s = new AutoSwap();
        Assert.Equal(AutoSwapKind.Wait, s.Decide(Limits(96, 10), null, On, 2, true, T0, Never).Kind);
        Assert.Equal(AutoSwapKind.Wait, s.Decide(Limits(99, 10), null, On, 2, false, T0, Never).Kind);
        Assert.Equal(AutoSwapKind.Switch, s.Decide(Limits(99, 10), null, On, 2, true, T0, Never).Kind);
    }

    [Fact]
    public void OffSwitchAndThreshold()
    {
        Assert.Equal(AutoSwapKind.None, new AutoSwap().Decide(Limits(99, 10), null, new(On: false), 0, false, T0, Never).Kind);
        Assert.Equal(AutoSwapKind.Switch, new AutoSwap().Decide(Limits(81, 10), null, new(Pct: 80), 0, false, T0, Never).Kind);
    }

    [Fact]
    public void SettingsRoundTripAndDefaults()
    {
        var path = Path.Combine(Path.GetTempPath(), $"autoswap-{Guid.NewGuid():N}.json");
        try
        {
            Assert.Equal(new AutoSwapSettings(), AutoSwapSettings.Load(path));
            new AutoSwapSettings(false, 90).Save(path);
            Assert.Equal(new AutoSwapSettings(false, 90), AutoSwapSettings.Load(path));
            File.WriteAllText(path, """{"pct":400}""");
            Assert.Equal(new AutoSwapSettings(), AutoSwapSettings.Load(path));
        }
        finally { File.Delete(path); }
    }
}
