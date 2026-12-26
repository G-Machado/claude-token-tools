namespace TokenChat.Core.Tests;

public class ManagerTabsHealthTests
{
    // the shape tab_health.py merged in on 2026-12-26: health fields on seen rows only, health_updated at the top
    const string WithHealth = """
        {
         "updated": "2026-12-26 16:18",
         "rows": [
          { "name": "a", "topic": "ta", "health": "warm", "cache_left_min": 59, "blocked": 0, "context_k": 82 },
          { "name": "b", "topic": "tb", "health": "cold+blocked", "cache_left_min": 0, "blocked": 1, "context_k": 140 },
          { "name": "c", "topic": "tc" },
          { "name": "d", "topic": "td", "health": "warm", "cache_left_min": 5, "blocked": true, "context_k": 20 }
         ],
         "health_updated": "2026-12-26 16:09"
        }
        """;

    static readonly DateTime At = new(2026, 12, 26, 16, 19, 0);

    [Fact]
    public void Parses_health_fields()
    {
        var f = ManagerTabs.Parse(WithHealth)!;
        Assert.Equal(new DateTime(2026, 12, 26, 16, 9, 0), f.HealthUpdated);
        Assert.Equal("warm", f.Rows[0].Health);
        Assert.Equal(59, f.Rows[0].CacheLeftMin);
        Assert.False(f.Rows[0].Blocked);
        Assert.Equal(82, f.Rows[0].ContextK);
        Assert.True(f.Rows[1].Blocked);
        Assert.True(f.Rows[3].Blocked);
        Assert.Equal("", f.Rows[2].Health);
        Assert.Null(f.Rows[2].CacheLeftMin);
    }

    [Fact]
    public void Cache_minutes_count_down_since_health_updated()
    {
        var f = ManagerTabs.Parse(WithHealth)!;
        var h = ManagerTabs.Health(f.Rows[0], f.HealthUpdated, At)!;
        Assert.Equal("warm", h.State);
        Assert.Equal(49, h.CacheLeft);
        Assert.Equal("warm 49m", h.Label);
        Assert.False(h.Stale);
        Assert.False(h.MustExit);
    }

    [Fact]
    public void Warm_that_runs_out_reads_cold_by_size()
    {
        var f = ManagerTabs.Parse(WithHealth)!;
        Assert.Equal("cold (small)", ManagerTabs.Health(f.Rows[3], f.HealthUpdated, At)!.State);
        Assert.Equal("cold", ManagerTabs.Health(f.Rows[0], f.HealthUpdated, At.AddMinutes(50))!.State);
    }

    [Fact]
    public void Cold_blocked_must_exit_and_no_health_is_null()
    {
        var f = ManagerTabs.Parse(WithHealth)!;
        Assert.True(ManagerTabs.Health(f.Rows[1], f.HealthUpdated, At)!.MustExit);
        Assert.Null(ManagerTabs.Health(f.Rows[2], f.HealthUpdated, At));
    }

    [Fact]
    public void Over_an_hour_or_no_time_is_stale()
    {
        var f = ManagerTabs.Parse(WithHealth)!;
        var h = ManagerTabs.Health(f.Rows[1], f.HealthUpdated, At.AddMinutes(61))!;
        Assert.True(h.Stale);
        Assert.Equal("cold+blocked?", h.Label);
        Assert.True(ManagerTabs.Health(f.Rows[1], null, At)!.Stale);
        Assert.Equal("gone", ManagerTabs.Health(f.Rows[2] with { Health = "gone" }, f.HealthUpdated, At)!.State);
    }

    [Fact]
    public void Merge_carries_health()
    {
        var f = ManagerTabs.Parse(WithHealth)!;
        var v = ManagerTabs.Merge(f, [new LiveTab(null, "ta", false, "82k")], new Dictionary<string, string>(), At);
        Assert.Equal("warm 49m", v[0].Health!.Label);
        Assert.Null(v[2].Health);
    }
}
