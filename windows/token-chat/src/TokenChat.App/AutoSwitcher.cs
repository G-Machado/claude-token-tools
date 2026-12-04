using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using TokenChat.Core;

namespace TokenChat.App;

/// <summary>Drives <see cref="AutoSwap"/>: asks it on every collect and every turn end, and does what it says -
/// switch, tell the tray and the phone, log a row. UI thread only, as the tabs are.</summary>
sealed class AutoSwitcher
{
    static readonly string LogPath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "token-auto-swap.log");
    /// <summary>A live event older than this says little about the account's pct now.</summary>
    static readonly TimeSpan LiveFresh = TimeSpan.FromMinutes(10);

    readonly ObservableCollection<SessionTab> _tabs;
    readonly Dispatcher _ui;
    readonly AutoSwap _swap = new();
    bool _running;
    string? _waitTold;
    DateTimeOffset _waitSince;

    /// <summary>title, text, warning: a balloon.</summary>
    public event Action<string, string, bool>? Notify;
    /// <summary>To every connected phone.</summary>
    public Action<JsonObject>? Broadcast { get; set; }
    public AutoSwapSettings Settings { get; private set; } = AutoSwapSettings.Load();

    public AutoSwitcher(ObservableCollection<SessionTab> tabs, Dispatcher ui)
    {
        _tabs = tabs;
        _ui = ui;
        foreach (var t in tabs) t.TurnEnded += OnTurnEnded;
        tabs.CollectionChanged += (_, e) =>
        {
            foreach (var t in e.OldItems?.OfType<SessionTab>() ?? []) t.TurnEnded -= OnTurnEnded;
            foreach (var t in e.NewItems?.OfType<SessionTab>() ?? []) t.TurnEnded += OnTurnEnded;
        };
        SessionTab.Feed.Value.Changed += () => _ui.BeginInvoke(() => _ = EvaluateAsync(false));
    }

    public void SetOn(bool on)
    {
        Settings = AutoSwapSettings.Load() with { On = on };
        Settings.Save();
    }

    // TurnEnded fires from the tab's event pump; hop to the UI thread, after the tab has set its state
    void OnTurnEnded() => _ui.BeginInvoke(() => _ = EvaluateAsync(true), DispatcherPriority.Background);

    async Task EvaluateAsync(bool turnEnded)
    {
        if (_running || SessionTab.Feed.Value.Snapshot is not { } feed) return;
        Settings = AutoSwapSettings.Load();   // the threshold is edited in the file
        var now = DateTimeOffset.UtcNow;
        var last = SessionControl.LastSwitchAt;
        var live = _tabs.Where(t => t.RateLimit?.FiveHour is not null && t.RateLimitAt > last && now - t.RateLimitAt < LiveFresh)
            .MaxBy(t => t.RateLimitAt)?.RateLimit!.FiveHour!.Utilization * 100;
        var working = _tabs.Count(t => t.State == "working");
        var d = _swap.Decide(feed.Limits, live, Settings, working, turnEnded, now, last);
        switch (d.Kind)
        {
            case AutoSwapKind.Wait:
                if (_waitTold == d.From + ">" + d.To) return;
                (_waitTold, _waitSince) = (d.From + ">" + d.To, now);
                Notify?.Invoke($"Auto-switch to account {d.To} is waiting",
                    $"5h at {d.Pct:0}% on account {d.From}; {d.Reason}. It switches once no tab is mid-turn (at {AutoSwap.ForcePct:0}%: at the next turn end).", false);
                return;
            case AutoSwapKind.NoSpare:
                Notify?.Invoke($"5h at {d.Pct:0}%: no account to switch to", d.Reason + ". Auto-switch stays armed.", true);
                return;
            case AutoSwapKind.Switch:
                break;
            default:
                return;
        }

        _running = true;
        try
        {
            var deferred = _waitTold == d.From + ">" + d.To ? (now - _waitSince).TotalSeconds : 0;
            _waitTold = null;
            var (windows, tokens, unparked) = SessionControl.SwitchBurn(feed);
            var error = await SessionControl.SwitchAccountAsync(d.To!);
            string title, text;
            if (error is null)
            {
                SessionTab.Feed.Value.Soon();
                title = $"Auto-switched to account {d.To} (5h at {d.Pct:0}% on {d.From})";
                text = windows == 0 ? "No warm window loses its cache."
                    : $"~{tokens / 1000:0}k rewrite at 2x across {windows} warm window{(windows == 1 ? "" : "s")}"
                      + (unparked.Count > 0 ? $"; over the park bar: {string.Join(", ", unparked)}" : "") + ".";
            }
            else
            {
                _swap.Failed(d.From!);
                (title, text) = ("Auto-switch failed", error + $" - tries again in {AutoSwap.Cooldown.TotalMinutes:0}m; or switch from the sidebar header.");
            }
            Notify?.Invoke(title, text, error is not null);
            Broadcast?.Invoke(new JsonObject
            {
                ["type"] = "swapped", ["n"] = d.To, ["error"] = error, ["auto"] = true, ["from"] = d.From, ["detail"] = text,
            });
            Log(d, live, deferred, tokens, windows, error);
        }
        finally { _running = false; }
    }

    static void Log(AutoSwapDecision d, double? live, double deferredSec, double burn, int windows, string? error)
    {
        var ci = CultureInfo.InvariantCulture;
        try
        {
            File.AppendAllText(LogPath, string.Join('\t', DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", ci), d.From, d.To,
                d.Pct.ToString("0.0", ci), live?.ToString("0.0", ci) ?? "", deferredSec.ToString("0", ci),
                burn.ToString("0", ci), windows.ToString(ci), error ?? "ok") + "\n");
        }
        catch (IOException) { }
    }
}
