using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using TokenChat.Core;

namespace TokenChat.App;

/// <summary>The pinned manager tab (~/.claude/tokenchat-manager.json): opened at startup when no tab is in its folder,
/// kept live through token-master.js, reopened when its claude dies (once per 5 min), followed through /handoff, and fed
/// /wrap and /ingest from its inbox while idle. The app submits them, as the answer-watcher does: Claude never types into
/// its own session. Decisions are in <see cref="ManagerTab"/>; this only wires them to tabs, files and a timer.</summary>
sealed class ManagerHost
{
    readonly ObservableCollection<SessionTab> _tabs;
    readonly Func<string, string, SessionTab> _open;
    readonly Action<SessionTab> _close;
    readonly Action<string> _say;
    readonly Dispatcher _dispatcher;
    readonly string _checkpoints = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "checkpoints");
    ManagerConfig? _cfg;
    SessionTab? _tab;
    bool _closedByUser, _sent, _turnEnded;
    DateTime? _lastReopen, _lastIngest;
    string? _liveSid;
    DispatcherTimer? _timer;
    FileSystemWatcher? _watch;

    /// <param name="open">A new tab in a folder with a first prompt, added and started.</param>
    /// <param name="close">A tab closed without asking (its claude already gone).</param>
    public ManagerHost(ObservableCollection<SessionTab> tabs, Func<string, string, SessionTab> open, Action<SessionTab> close,
        Action<string> say, Dispatcher dispatcher) => (_tabs, _open, _close, _say, _dispatcher) = (tabs, open, close, say, dispatcher);

    /// <summary>After the launch request is handled, so a Restore's manager tab is found rather than doubled.</summary>
    public void Start()
    {
        _cfg = ManagerConfig.Load(ManagerConfig.DefaultPath);
        if (_cfg is null) return;
        if (!Directory.Exists(_cfg.Cwd)) { ManagerLog.Append($"no folder {_cfg.Cwd}: manager tab off"); return; }
        ManagerLog.Append($"start cwd={_cfg.Cwd} live={_cfg.Live} wrap={_cfg.Wrap} ingest={_cfg.Ingest}>{_cfg.IngestAt}");
        _timer = new DispatcherTimer(TimeSpan.FromSeconds(30), DispatcherPriority.Background, (_, _) => Tick(), _dispatcher);
        _timer.Start();
        try
        {
            Directory.CreateDirectory(_cfg.Inbox);
            _watch = new FileSystemWatcher(_cfg.Inbox, "*.md") { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName };
            _watch.Created += (_, _) => _dispatcher.BeginInvoke(Tick);
            _watch.Renamed += (_, _) => _dispatcher.BeginInvoke(Tick);
            _watch.EnableRaisingEvents = true;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { _watch = null; }
        Tick();
    }

    public void Stop()
    {
        _timer?.Stop();
        _watch?.Dispose();
    }

    /// <summary>True for the manager tab: its close asks first.</summary>
    public bool Holds(SessionTab t) => _cfg is not null && t == _tab;

    /// <summary>The row's (or the remote page's) close: the user meant it, so no reopen until TokenChat restarts.</summary>
    public void Closing(SessionTab t)
    {
        if (t != _tab) return;
        _closedByUser = true;
        Release();
        ManagerLog.Append($"closed by the user sid={t.SessionId}");
    }

    /// <summary>A /handoff's new session took the manager's slot: it is the manager now.</summary>
    public void HandedOver(SessionTab prev, SessionTab next)
    {
        if (prev != _tab) return;
        ManagerLog.Append($"handoff from sid={prev.SessionId}");
        Adopt(next);
    }

    void Adopt(SessionTab t)
    {
        Release();
        _tab = t;
        _tab.IsManager = true;
        _tab.TurnEnded += OnTurnEnded;
        _sent = false;
        _turnEnded = false;
    }

    void Release()
    {
        if (_tab is null) return;
        _tab.TurnEnded -= OnTurnEnded;
        _tab.IsManager = false;
        _tab = null;
    }

    void OnTurnEnded() => _dispatcher.BeginInvoke(() =>
    {
        _sent = false;
        _turnEnded = true;
        Tick();
    });

    void Tick()
    {
        if (_cfg is not { } cfg) return;
        var now = DateTime.Now;
        // a restored or user-opened tab in the folder is the manager; so is the heir of a handoff the host missed
        if (_tab is null || !_tabs.Contains(_tab) || _tab.HandedOff)
        {
            Release();
            if (_tabs.FirstOrDefault(t => !t.HandedOff && !t.IsReplay && ManagerTab.IsManager(cfg, t.Options.WorkingDirectory)) is { } found)
                Adopt(found);
        }
        if (_tab is null)
        {
            if (ManagerTab.NeedsOpen(cfg, _tabs.Where(t => !t.HandedOff).Select(t => (string?)t.Options.WorkingDirectory), _closedByUser)
                && ManagerTab.ShouldReopen(_lastReopen, now))
                Open(_lastReopen is null ? "open" : "reopen (tab gone)");
            return;
        }
        if (_tab.Exited)
        {
            if (!ManagerTab.ShouldReopen(_lastReopen, now)) return;
            var dead = _tab;
            Release();
            ManagerLog.Append($"exited sid={dead.SessionId}");
            _close(dead);
            Open("reopen (claude exited)");
            return;
        }
        EnsureLive(cfg);
        Feed(cfg, now);
    }

    void Open(string why)
    {
        var prompt = ManagerTab.FirstPrompt(_cfg!, _checkpoints);
        _lastReopen = DateTime.Now;
        ManagerLog.Append($"{why} prompt={prompt}");
        Adopt(_open(_cfg!.Cwd, prompt));
        _say($"manager tab opened ({why})");
    }

    /// <summary>Once per sid, after its first turn: a handed-off manager's handover (its first turn) has moved live by then,
    /// so the new sid is not made live beside the old one and over token-master's cap.</summary>
    void EnsureLive(ManagerConfig cfg)
    {
        if (!cfg.Live || !_turnEnded || _tab?.SessionId is not { } sid || sid == _liveSid) return;
        _liveSid = sid;
        if (MasterState.Load(sid)?.Live == true) { ManagerLog.Append($"live already sid={sid}"); return; }
        var script = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "token-master.js");
        _ = Task.Run(() =>
        {
            try
            {
                var psi = new ProcessStartInfo("node") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                foreach (var a in new[] { script, "on", "--plan", cfg.Checkpoint, "--live", "--sid", sid }) psi.ArgumentList.Add(a);
                using var p = Process.Start(psi)!;
                var err = p.StandardError.ReadToEnd();
                p.StandardOutput.ReadToEnd();
                p.WaitForExit(30_000);
                ManagerLog.Append($"live sid={sid} exit={p.ExitCode} {err.Trim().ReplaceLineEndings(" ")}");
                if (p.ExitCode == 3) _dispatcher.BeginInvoke(() => _say("manager not live: over the live-master cap (token-master exit 3)"));
            }
            catch (Exception e) { ManagerLog.Append($"live sid={sid} failed: {e.Message}"); }
        });
    }

    async void Feed(ManagerConfig cfg, DateTime now)
    {
        if (_tab is not { } tab || _sent || tab.Busy || !tab.IsReady) return;
        int count, comments;
        try
        {
            var files = Directory.EnumerateFiles(cfg.Inbox, "*.md").ToList();
            count = ManagerTab.InboxCount(files);
            comments = ManagerTab.CommentCount(files);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        var wrap = File.Exists(cfg.WrapRequest);
        var cmd = ManagerTab.Trigger(cfg, ManagerTab.CanIngest(_lastIngest, now) ? count : 0, wrap, idle: true,
            ManagerTab.CanIngestComments(_lastIngest, now) ? comments : 0);
        if (cmd is null) return;
        if (cmd == "/wrap")
            try
            {
                var done = ManagerTab.DoneWrapRequest(cfg, now);
                Directory.CreateDirectory(Path.GetDirectoryName(done)!);
                File.Move(cfg.WrapRequest, done);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                ManagerLog.Append($"wrap request not moved: {e.Message}; not sent");
                return;
            }
        else _lastIngest = now;
        _sent = true;
        ManagerLog.Append($"send {cmd} sid={tab.SessionId} inbox={count} comments={comments}");
        await tab.SendAsync(cmd);
    }
}
