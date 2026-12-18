using System.Globalization;
using System.Text.Json.Nodes;

namespace TokenChat.Core;

/// <summary>Auto-switch on/off and its threshold, across restarts: <c>~/.claude/tokenchat-autoswap.json</c>
/// (<c>{"on":true,"pct":95}</c>; the threshold is edited in the file, the tray toggles on/off).</summary>
public sealed record AutoSwapSettings(bool On = true, double Pct = 95)
{
    public static readonly string FilePath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "tokenchat-autoswap.json");

    public static AutoSwapSettings Load(string? path = null)
    {
        try
        {
            var o = JsonNode.Parse(File.ReadAllText(path ?? FilePath));
            var pct = (double?)o?["pct"] ?? 95;
            return new((bool?)o?["on"] ?? true, pct is > 0 and <= 100 ? pct : 95);
        }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException or InvalidOperationException or FormatException)
        { return new(); }
    }

    public void Save(string? path = null)
    {
        try { File.WriteAllText(path ?? FilePath, new JsonObject { ["on"] = On, ["pct"] = Pct }.ToJsonString()); }
        catch (IOException) { }
    }
}

public enum AutoSwapKind { None, Wait, NoSpare, Switch }

/// <param name="From">the active account</param>
/// <param name="To">the spare it switches to (Switch, Wait)</param>
/// <param name="Pct">the 5h % the decision used: the larger of cswap's and the live sessions'</param>
public sealed record AutoSwapDecision(AutoSwapKind Kind, string? From = null, string? To = null, double Pct = 0, string Reason = "");

/// <summary>Switch accounts before the 5-hour window runs out, not after a refusal (2026-12-04): once the active
/// account reaches the threshold and a spare has room, switch at a moment no tab is mid-turn. Pure: the app feeds it
/// the limits block, the live sessions' pct, how many tabs are working and the last switch time, and acts on the answer.
/// Once per account window: an account that fired is re-armed only when its pct falls back below threshold - 10 (its
/// window reset). Any switch (header, phone, LimitSwap) starts a cooldown, since the new account's numbers are stale
/// until cswap polls it again.</summary>
public sealed class AutoSwap
{
    public static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(10);
    /// <summary>Above this, waiting for every tab to go idle is no longer affordable: switch at the next turn end.</summary>
    public const double ForcePct = 99;
    public const double RearmGap = 10;
    public const double MinRoomPct = 20;

    readonly HashSet<string> _fired = [];
    readonly HashSet<string> _toldNoSpare = [];
    DateTimeOffset _attemptAt = DateTimeOffset.MinValue;

    /// <param name="livePct">the newest live rate_limit_event 5h utilization (0-100) from a session, taken after the
    /// last switch; null when none is that fresh</param>
    /// <param name="working">tabs mid-turn right now</param>
    /// <param name="turnEnded">this call comes from a turn end (the moment a forced switch may take)</param>
    public AutoSwapDecision Decide(JsonObject? limits, double? livePct, AutoSwapSettings settings, int working,
        bool turnEnded, DateTimeOffset now, DateTimeOffset lastSwitchAt)
    {
        var accounts = (limits?["accounts"] as JsonArray)?.OfType<JsonObject>().ToList() ?? [];
        // re-arm: an account back under the bar has had its window reset
        foreach (var a in accounts)
            if (Num(a, "five_hour_pct") < Line(a, settings) - RearmGap && Num(a, "seven_day_pct") < LimitSwap.Cap(a))
            { _fired.Remove(Str(a, "n")); _toldNoSpare.Remove(Str(a, "n")); }

        if (!settings.On) return new(AutoSwapKind.None, Reason: "off");
        var active = accounts.FirstOrDefault(a => Num(a, "active") == 1);
        if (active is null) return new(AutoSwapKind.None, Reason: "no active account");
        var from = Str(active, "n");
        var pct = Math.Max(Num(active, "five_hour_pct"), livePct ?? 0);
        var cap = LimitSwap.Cap(active);
        var weekOver = Num(active, "seven_day_pct") >= cap;
        if (pct < Line(active, settings) && !weekOver) return new(AutoSwapKind.None, from, Pct: pct, Reason: "under the threshold");
        if (_fired.Contains(from)) return new(AutoSwapKind.None, from, Pct: pct, Reason: "already switched away this window");
        var last = lastSwitchAt > _attemptAt ? lastSwitchAt : _attemptAt;
        if (now - last < Cooldown) return new(AutoSwapKind.None, from, Pct: pct, Reason: "cooldown after a switch");

        var to = LimitSwap.SpareAccount(limits, MinRoomPct);
        if (to is null)
            return _toldNoSpare.Add(from)
                ? new(AutoSwapKind.NoSpare, from, Pct: pct, Reason: $"no spare account with {MinRoomPct:0}% of its 5-hour window left")
                : new(AutoSwapKind.None, from, Pct: pct, Reason: "no spare (told)");
        // a capped account is a hard ceiling: past it the switch takes at the next turn end, not when all tabs idle
        var force = cap < 100 ? pct >= cap || weekOver : pct >= ForcePct;
        if (working > 0 && !(force && turnEnded))
            return new(AutoSwapKind.Wait, from, to, pct, $"{working} tab{(working == 1 ? "" : "s")} working");

        _fired.Add(from);
        _attemptAt = now;
        return new(AutoSwapKind.Switch, from, to, pct, working > 0 ? $"forced at {pct:0}% with {working} working" : "all tabs between turns");
    }

    /// <summary>The 5h switch line: the global setting, or the account's own cap when that is lower.</summary>
    static double Line(JsonObject a, AutoSwapSettings s) => Math.Min(s.Pct, LimitSwap.Cap(a));

    /// <summary>The switch failed: the account may fire again once the cooldown has run.</summary>
    public void Failed(string from) => _fired.Remove(from);

    static string Str(JsonObject o, string k) => o[k] is JsonValue v ? v.ToString() : "";
    static double Num(JsonObject o, string k) => o[k] is JsonValue v && double.TryParse(v.ToString(), NumberStyles.Float,
        CultureInfo.InvariantCulture, out var d) ? d : 0;
}
