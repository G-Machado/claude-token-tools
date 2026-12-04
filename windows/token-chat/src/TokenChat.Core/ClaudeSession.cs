using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using TokenChat.Core.Analytics;
using TokenChat.Core.Protocol;

namespace TokenChat.Core;

public sealed class ClaudeProtocolException(string message) : Exception(message);

/// <summary>One headless claude process: a pump reads stdout into <see cref="Events"/> after updating
/// usage, rate limit and pending state; the methods write stdin. One session, one front end.</summary>
public sealed class ClaudeSession : IAsyncDisposable
{
    readonly IClaudeTransport _transport;
    readonly Channel<ClaudeEvent> _events = Channel.CreateUnbounded<ClaudeEvent>(new UnboundedChannelOptions { SingleReader = true });
    readonly ConcurrentDictionary<string, TaskCompletionSource<ControlResponseEvent>> _pending = new();
    readonly ConcurrentDictionary<string, byte> _openPrompts = new(); // can_use_tool requests awaiting an answer
    readonly TurnRecorder _recorder = new();
    readonly SessionUsageFile? _usageFile;
    readonly CancellationTokenSource _cts = new();
    Task? _pump;
    Task? _usageHeartbeat;
    int _nextRequest;
    int _turnsInFlight;
    int _injected; // InjectAsync messages not yet absorbed by a tool boundary

    /// <summary>usageFile: written on every main-chain request. Null for replays, which must not look live.</summary>
    public ClaudeSession(IClaudeTransport transport, SessionUsageFile? usageFile = null)
    {
        _transport = transport;
        _usageFile = usageFile;
    }

    /// <summary>Single reader. Completes when the process exits, faulted if the pump failed.</summary>
    public ChannelReader<ClaudeEvent> Events => _events.Reader;

    public UsageSnapshot Usage => _recorder.Ledger.Snapshot;
    /// <summary>One per result so far, for the Analytics tab; the list is swapped whole on each result.</summary>
    public IReadOnlyList<TurnRecord> Turns => _recorder.Turns;
    public RateLimitEvent? RateLimit { get; private set; }
    /// <summary>When <see cref="RateLimit"/> arrived: an event from before an account switch describes the old account.</summary>
    public DateTimeOffset RateLimitAt { get; private set; }
    public InitEvent? Init { get; private set; }
    /// <summary>initialize response: account, models, commands, agents, pid.</summary>
    public JsonObject? InitializeInfo { get; private set; }
    public string? SessionId => Init?.SessionId;
    /// <summary>From each turn's init, else the last <see cref="SetPermissionModeAsync"/>; null before either.
    /// init says default for what --permission-mode calls manual.</summary>
    public string? PermissionMode { get; private set; }

    /// <summary>No turn running and no permission or question waiting: safe to hand off, compact or park.</summary>
    public bool AtCleanPoint => Volatile.Read(ref _turnsInFlight) == 0 && _openPrompts.IsEmpty;

    public static Task<ClaudeSession> StartAsync(LaunchOptions options, TimeSpan? handshakeTimeout = null, CancellationToken ct = default) =>
        HandshakeOrDisposeAsync(new ClaudeSession(new ProcessTransport(ClaudeLauncher.Build(options)),
            new SessionUsageFile(SessionUsageFile.DefaultDir)), handshakeTimeout, ct);

    /// <summary>Over any transport: a <see cref="ReplayTransport"/> for --preview.</summary>
    public static Task<ClaudeSession> StartAsync(IClaudeTransport transport, TimeSpan? handshakeTimeout = null, CancellationToken ct = default) =>
        HandshakeOrDisposeAsync(new ClaudeSession(transport), handshakeTimeout, ct);

    static async Task<ClaudeSession> HandshakeOrDisposeAsync(ClaudeSession session, TimeSpan? handshakeTimeout, CancellationToken ct)
    {
        try
        {
            await session.HandshakeAsync(handshakeTimeout ?? TimeSpan.FromSeconds(60), ct);
            return session;
        }
        catch
        {
            await session.DisposeAsync();
            throw;
        }
    }

    /// <summary>Starts the stdout pump. Idempotent; <see cref="HandshakeAsync"/> calls it.</summary>
    public void Start()
    {
        _pump ??= Task.Run(PumpAsync);
        if (_usageFile is not null) _usageHeartbeat ??= KeepUsageFileLiveAsync(_usageFile);
    }

    /// <summary>Once a minute while claude runs, so an idle window still reads as open (<see cref="SessionUsageFile.Touch"/>).</summary>
    async Task KeepUsageFileLiveAsync(SessionUsageFile file)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        try
        {
            while (await timer.WaitForNextTickAsync(_cts.Token) && _pump is { IsCompleted: false })
                if (Init is { } init) file.Touch(init.SessionId);
        }
        catch (OperationCanceledException) { }
    }

    public async Task HandshakeAsync(TimeSpan timeout, CancellationToken ct = default)
    {
        Start();
        var r = await RequestAsync(Outbound.Initialize, ct).WaitAsync(timeout, ct);
        if (!r.Success) throw new ClaudeProtocolException("initialize failed: " + r.Error);
        InitializeInfo = r.Response;
    }

    public Task SendAsync(string text, CancellationToken ct = default) => SendLineAsync(Outbound.UserText(text), ct);

    /// <summary>Content blocks, e.g. <see cref="Outbound.TextBlock"/> and <see cref="Outbound.ImageBlock"/>.</summary>
    public Task SendAsync(JsonArray blocks, CancellationToken ct = default) => SendLineAsync(Outbound.User(blocks), ct);

    /// <summary>Stops the running turn; a result with subtype error_during_execution follows.</summary>
    public async Task InterruptAsync(CancellationToken ct = default)
    {
        var r = await RequestAsync(Outbound.Interrupt, ct);
        if (!r.Success) throw new ClaudeProtocolException("interrupt failed: " + r.Error);
    }

    /// <summary>Switches mode in the running process, mid-turn included, like shift+tab in the terminal.</summary>
    public async Task SetPermissionModeAsync(string mode, CancellationToken ct = default)
    {
        var r = await RequestAsync(id => Outbound.SetPermissionMode(id, mode), ct);
        if (!r.Success) throw new ClaudeProtocolException("set_permission_mode failed: " + r.Error);
        PermissionMode = mode;
    }

    /// <summary>Changes effort in the running process, mid-turn included: the next API request uses it. Session only,
    /// settings.json untouched; null is the account default.</summary>
    public async Task SetEffortAsync(string? level, CancellationToken ct = default)
    {
        var r = await RequestAsync(id => Outbound.SetEffort(id, level), ct);
        if (!r.Success) throw new ClaudeProtocolException("apply_flag_settings failed: " + r.Error);
    }

    /// <summary>updatedPermissions as from <see cref="PermissionRules.ForSession"/>; a setMode among them moves <see cref="PermissionMode"/>.</summary>
    public async Task AllowAsync(PermissionRequest p, JsonObject? updatedInput = null, JsonArray? updatedPermissions = null,
        CancellationToken ct = default)
    {
        await ReplyAsync(p.RequestId, Outbound.Allow(p.RequestId, updatedInput ?? p.Input, updatedPermissions), ct);
        if (updatedPermissions?.OfType<JsonObject>().LastOrDefault(u => Json.Str(u["type"]) == "setMode") is { } m)
            PermissionMode = Json.Str(m["mode"]) ?? PermissionMode;
    }

    public Task DenyAsync(string requestId, string message, CancellationToken ct = default) =>
        ReplyAsync(requestId, Outbound.Deny(requestId, message), ct);

    /// <summary>answers maps question text to the chosen option label.</summary>
    public Task AnswerAsync(QuestionRequest q, IReadOnlyDictionary<string, string> answers, CancellationToken ct = default) =>
        ReplyAsync(q.RequestId, Outbound.Answer(q, answers), ct);

    /// <summary>Writes a message into the running turn without interrupting it. The CLI folds it in at the next main-chain
    /// tool result ("absorbed_mid_turn": one result for both); with no tool boundary left it runs as its own turn after
    /// this one (second init and result) - probed on 2.1.287, 2026-10-23. Not counted until that is known.</summary>
    public async Task InjectAsync(string text, JsonArray? blocks = null, CancellationToken ct = default)
    {
        Interlocked.Increment(ref _injected);
        await _transport.WriteLineAsync(blocks is null ? Outbound.UserText(text) : Outbound.User(blocks), ct);
    }

    async Task SendLineAsync(string line, CancellationToken ct)
    {
        Interlocked.Increment(ref _turnsInFlight);
        await _transport.WriteLineAsync(line, ct);
    }

    async Task ReplyAsync(string requestId, string line, CancellationToken ct)
    {
        await _transport.WriteLineAsync(line, ct);
        _openPrompts.TryRemove(requestId, out _);
    }

    async Task<ControlResponseEvent> RequestAsync(Func<string, string> build, CancellationToken ct)
    {
        var id = "tc-" + Interlocked.Increment(ref _nextRequest);
        var tcs = new TaskCompletionSource<ControlResponseEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        try
        {
            await _transport.WriteLineAsync(build(id), ct);
            return await tcs.Task.WaitAsync(ct);
        }
        finally { _pending.TryRemove(id, out _); }
    }

    async Task PumpAsync()
    {
        Exception? fault = null;
        try
        {
            await foreach (var line in _transport.ReadLinesAsync(_cts.Token))
            {
                var e = EventParser.Parse(line);
                await ObserveAsync(e);
                await _events.Writer.WriteAsync(e, _cts.Token);
            }
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested) { }
        catch (Exception ex) { fault = ex; }
        finally
        {
            _events.Writer.TryComplete(fault);
            foreach (var p in _pending.Values) p.TrySetException(fault ?? new ClaudeProtocolException("claude exited"));
        }
    }

    async ValueTask ObserveAsync(ClaudeEvent e)
    {
        var ledger = _recorder.Ledger;
        var requests = ledger.Snapshot.Requests;
        _recorder.Apply(e);
        if (ledger.Snapshot.Requests != requests && _usageFile is not null && Init is { } init)
            _usageFile.Write(init.SessionId, init.Cwd, ledger.Snapshot.Context, ledger.Snapshot.Requests, DateTimeOffset.UtcNow);
        switch (e)
        {
            case InitEvent i:
                Init = i;
                PermissionMode = i.PermissionMode == "default" ? "manual" : i.PermissionMode;
                break;
            case RateLimitEvent r: RateLimit = r; RateLimitAt = DateTimeOffset.UtcNow; break;
            case PermissionRequest p: _openPrompts[p.RequestId] = 0; break;
            case QuestionRequest q: _openPrompts[q.RequestId] = 0; break;
            case PromptCancelledEvent c: _openPrompts.TryRemove(c.RequestId, out _); break;
            case UserEvent { ParentToolUseId: null, Content: JsonArray blocks }
                when blocks.Any(b => Json.Str(b?["type"]) == "tool_result"):
                Interlocked.Exchange(ref _injected, 0); // a tool boundary: injected messages were absorbed into this turn
                break;
            case ResultEvent:
                if (Interlocked.Decrement(ref _turnsInFlight) < 0) Interlocked.Exchange(ref _turnsInFlight, 0);
                // Not absorbed: the CLI runs them next as a turn of their own. Counted as one; a batch split into
                // several turns only reopens AtCleanPoint early, which sends the app queue as an ordinary message.
                if (Interlocked.Exchange(ref _injected, 0) > 0) Interlocked.Increment(ref _turnsInFlight);
                _openPrompts.Clear(); // a prompt left open when its turn ends was withdrawn by an interrupt
                break;
            case ControlResponseEvent c when _pending.TryGetValue(c.RequestId, out var tcs):
                tcs.TrySetResult(c);
                break;
            case UnhandledControlRequest u:
                await _transport.WriteLineAsync(Outbound.ControlError(u.RequestId, $"token-chat does not handle {u.Subtype}"), _cts.Token);
                break;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync();
        await _transport.DisposeAsync();
        if (_pump is not null) await _pump;
        if (_usageHeartbeat is not null) await _usageHeartbeat;
        _cts.Dispose();
    }
}
