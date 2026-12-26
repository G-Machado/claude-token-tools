using System.Collections.ObjectModel;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using TokenChat.Core;
using TokenChat.Core.Remote;
using TokenChat.Core.Transcript;

namespace TokenChat.App;

/// <summary>TokenChat in a browser on the LAN (the Quest's, a phone's): one page, state over a WebSocket, actions back.
/// The page is the same sessions drawn in HTML, so the device's own keyboard and dictation work. Off until started.
/// A device pairs once with the 6-digit <see cref="Code"/> shown here and keeps a cookie; the code then rotates.
/// Everything that touches a tab runs on the UI thread, as the tabs do.</summary>
sealed class RemoteServer(ObservableCollection<SessionTab> tabs, Dispatcher ui)
{
    public const int Port = 8765;
    const string Cookie = "tokenchat";
    static readonly string TokenFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "tokenchat-remote-tokens");

    readonly HashSet<string> _tokens = Load();
    readonly Dictionary<SessionTab, int> _tabIds = [];
    readonly List<Client> _clients = [];
    WebApplication? _app;
    DispatcherTimer? _tick;
    int _wrong, _nextTab, _nextAid;
    DateTime _pairShutUntil;
    // the attention feed: every tab's pending cards under a server-wide id, so an app can answer one from a
    // notification without selecting its tab (row ids belong to one page's projection of one tab)
    readonly Dictionary<TranscriptItem, int> _aids = [];
    readonly Dictionary<int, (SessionTab Tab, TranscriptItem Item)> _byAid = [];
    JsonObject _attention = new() { ["type"] = "attention", ["pending"] = new JsonArray() };
    string? _lastAttention;
    readonly Dictionary<SessionTab, string> _lastState = [];

    /// <summary>Hold the PC out of sleep while the server is on (the display may still turn off), so a phone away from
    /// home still reaches it with the lid closed. Takes effect at once while the server is on.</summary>
    public bool KeepAwake
    {
        get => _keepAwake;
        set { _keepAwake = value; if (IsOn) Awake(value); }
    }
    bool _keepAwake = true;

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern uint SetThreadExecutionState(uint flags);
    const uint EsContinuous = 0x80000000, EsSystemRequired = 0x00000001;
    // per thread: set on the UI thread, which lives as long as the app
    void Awake(bool on) => ui.Invoke(() => SetThreadExecutionState(on ? EsContinuous | EsSystemRequired : EsContinuous));

    public bool IsOn => _app is not null;
    public string Code { get; private set; } = NewCode();
    /// <summary>The pairing code changed (a device paired, or too many wrong tries).</summary>
    public event Action? CodeChanged;

    /// <summary>Where a device on the LAN (or the tailnet, 100.x) reaches the page.</summary>
    public static IReadOnlyList<string> Urls() =>
        [.. NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !a.Address.ToString().StartsWith("169.254."))
            .Select(a => $"http://{a.Address}:{Port}/")];

    public async Task StartAsync()
    {
        if (_app is not null) return;
        var b = WebApplication.CreateSlimBuilder();
        b.Logging.ClearProviders();
        b.WebHost.UseKestrel(o => o.Listen(IPAddress.Any, Port));
        var app = b.Build();
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(20) });
        app.MapGet("/", () => Results.Content(Page(), "text/html; charset=utf-8"));
        app.MapGet("/theme.css", async () => Results.Content(await ui.InvokeAsync(ThemeCss), "text/css; charset=utf-8"));
        app.MapGet("/theme.json", async () => Results.Content(await ui.InvokeAsync(ThemeJson), "application/json; charset=utf-8"));
        app.MapPost("/pair", (Func<HttpContext, Task<IResult>>)Pair);
        // the Editor tab's scene image, behind the same pairing cookie as the socket
        app.MapGet("/editor/{id:int}.png", (HttpContext ctx, int id) =>
        {
            if (!Paired(ctx)) return Results.StatusCode(401);
            if (UnityEditorLink.ById(id) is not { } l || !File.Exists(l.PngPath)) return Results.NotFound();
            try { return Results.File(File.ReadAllBytes(l.PngPath), "image/png"); }
            catch (IOException) { return Results.StatusCode(503); }   // mid-swap: the page asks again on the next version
        });
        // the Android app's newest debug build, for a paired phone's browser to install from (no cable, no adb)
        app.MapGet("/app.apk", (HttpContext ctx) =>
        {
            if (!Paired(ctx)) return Results.StatusCode(401);
            return Apk() is { } apk
                ? Results.File(File.ReadAllBytes(apk), "application/vnd.android.package-archive", "tokenchat-remote.apk")
                : Results.NotFound();
        });
        app.Map("/ws", Socket);
        await app.StartAsync();
        _app = app;
        _tick = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, (_, _) => Tick(), ui);
        _tick.Start();
        // a board/tasks write (claim, plan, note, done) re-sends 'org' at once; PushOrg drops an unchanged payload
        BoardQueue.Changed += () => ui.BeginInvoke(PushOrgs);
        BoardQueue.Watch();
        if (KeepAwake) Awake(true);
    }

    public async Task StopAsync()
    {
        Awake(false);
        _tick?.Stop();
        _tick = null;
        foreach (var c in _clients.ToList()) c.Close();
        if (_app is { } app) { _app = null; await app.StopAsync(); await app.DisposeAsync(); }
    }

    static string NewCode() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("000000");

    static HashSet<string> Load()
    {
        try { return [.. File.ReadAllLines(TokenFile).Where(l => l.Length > 0)]; }
        catch (IOException) { return []; }
    }

    /// <summary>Run from the clone (bin\Debug\net10.0-windows under the project), the page is read from the source file
    /// on every load, so an edit to Remote\index.html shows on a browser reload with no restart; else the embedded copy.</summary>
    static readonly string? PageSource = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Remote", "index.html")) is var p && File.Exists(p) ? p : null;

    /// <summary>android/tokenchat-remote's debug APK in the clone this app runs from (walking up from bin), or null.</summary>
    static string? Apk()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var apk = Path.Combine(d.FullName, "android", "tokenchat-remote", "app", "build", "outputs", "apk", "debug", "app-debug.apk");
            if (File.Exists(apk)) return apk;
        }
        return null;
    }

    /// <summary>The served APK's versionCode/versionName from AGP's output-metadata.json beside it (the app offers the
    /// update when its own versionCode is lower), or null with no APK or no metadata.</summary>
    static JsonObject? ApkVersion()
    {
        if (Apk() is not { } apk) return null;
        try
        {
            var meta = JsonNode.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(apk)!, "output-metadata.json")));
            if (meta?["elements"]?[0] is not JsonObject e || e["versionCode"]?.GetValue<int>() is not int code) return null;
            return new() { ["code"] = code, ["name"] = e["versionName"]?.GetValue<string>(), ["size"] = new FileInfo(apk).Length };
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidOperationException) { return null; }
    }

    static string Page()
    {
        if (PageSource is { } src) try { return File.ReadAllText(src); } catch (IOException) { }
        using var s = typeof(RemoteServer).Assembly.GetManifestResourceStream("remote.index.html")!;
        return new StreamReader(s).ReadToEnd();
    }

    /// <summary>The app's own brushes and fonts (Theme.xaml, as loaded) as CSS variables, <c>--Card</c>, <c>--Ui</c>...,
    /// so the page takes every colour from the same place the window does and cannot drift from it.</summary>
    static string ThemeCss()
    {
        var css = new StringBuilder(":root {\n");
        foreach (var (k, v) in ThemeResources())
            switch (v)
            {
                case SolidColorBrush b:
                    var c = b.Color;
                    css.Append(FormattableString.Invariant($"  --{k}: rgba({c.R},{c.G},{c.B},{c.A / 255.0:0.###});\n"));
                    break;
                case FontFamily f:
                    css.Append($"  --{k}: \"{f.Source}\", system-ui, sans-serif;\n");
                    break;
            }
        return css.Append("}\n").ToString();
    }

    /// <summary>The same brushes for the Android app: <c>{"colors": {"Card": "#AARRGGBB", ...}}</c>, Android's own order.</summary>
    static string ThemeJson()
    {
        var colors = new JsonObject();
        foreach (var (k, v) in ThemeResources())
            if (v is SolidColorBrush { Color: var c }) colors[k] = $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
        return new JsonObject { ["colors"] = colors }.ToJsonString();
    }

    static IEnumerable<(string Key, object Value)> ThemeResources()
    {
        var found = new List<(string, object)>();
        void Walk(System.Windows.ResourceDictionary d)
        {
            foreach (var m in d.MergedDictionaries) Walk(m);
            foreach (var key in d.Keys)
                if (key is string k && d[k] is { } v) found.Add((k, v));
        }
        Walk(System.Windows.Application.Current.Resources);
        return found;
    }

    /// <summary>The page's cookie, or the app's <c>Authorization: Bearer</c> header with the same token.</summary>
    bool Paired(HttpContext ctx)
    {
        if (ctx.Request.Cookies.TryGetValue(Cookie, out var t) && t is not null && _tokens.Contains(t)) return true;
        var auth = ctx.Request.Headers.Authorization.ToString();
        return auth.StartsWith("Bearer ", StringComparison.Ordinal) && _tokens.Contains(auth["Bearer ".Length..].Trim());
    }

    async Task<IResult> Pair(HttpContext ctx)
    {
        var form = await ctx.Request.ReadFormAsync();
        var given = form["code"].ToString().Trim();
        return await ui.InvokeAsync(() =>
        {
            if (DateTime.UtcNow < _pairShutUntil) return Results.StatusCode(429);
            if (given != Code)
            {
                // a guess per try out of a million; after five the code moves and pairing shuts for a minute,
                // so a LAN brute force runs at five guesses a minute
                if (++_wrong >= 5) { _wrong = 0; _pairShutUntil = DateTime.UtcNow.AddMinutes(1); Code = NewCode(); CodeChanged?.Invoke(); }
                return Results.Unauthorized();
            }
            var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
            _tokens.Add(token);
            File.WriteAllLines(TokenFile, _tokens);
            _wrong = 0;
            Code = NewCode();
            CodeChanged?.Invoke();
            ctx.Response.Cookies.Append(Cookie, token, new CookieOptions
                { HttpOnly = true, SameSite = SameSiteMode.Strict, MaxAge = TimeSpan.FromDays(365) });
            // the app keeps the token itself and sends it as a Bearer header
            if (ctx.Request.Headers.Accept.ToString().Contains("application/json"))
                return Results.Content(new JsonObject { ["token"] = token, ["name"] = Environment.MachineName }.ToJsonString(),
                                       "application/json; charset=utf-8");
            return Results.Ok();
        });
    }

    async Task Socket(HttpContext ctx)
    {
        if (!ctx.WebSockets.IsWebSocketRequest) { ctx.Response.StatusCode = 400; return; }
        if (!Paired(ctx)) { ctx.Response.StatusCode = 401; return; }
        using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
        var client = new Client(ws);
        await ui.InvokeAsync(() =>
        {
            _clients.Add(client);
            client.Send(Hello());
            client.Send(TabList());
            client.Send(_attention);
        });
        var send = client.PumpAsync();
        try
        {
            var buf = new byte[64 * 1024];
            while (ws.State == WebSocketState.Open)
            {
                using var msg = new MemoryStream();
                WebSocketReceiveResult r;
                do
                {
                    r = await ws.ReceiveAsync(buf, ctx.RequestAborted);
                    if (r.MessageType == WebSocketMessageType.Close) break;
                    msg.Write(buf, 0, r.Count);
                } while (!r.EndOfMessage);
                if (r.MessageType == WebSocketMessageType.Close) break;
                if (JsonNode.Parse(msg.ToArray()) is JsonObject op)
                    await await ui.InvokeAsync(() => ActAsync(client, op));
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException) { }
        finally
        {
            await ui.InvokeAsync(() => { _clients.Remove(client); client.Close(); });
            await send;
        }
    }

    /// <summary>One message from the page. Every action is a method the tab already has; the page names rows by the ids
    /// its projection gave them.</summary>
    async Task ActAsync(Client c, JsonObject op)
    {
        // the Editor tab names a project, not a tab
        switch ((string?)op["op"])
        {
            case "editor-open" when UnityEval.ProjectRoot((string?)op["root"]) is { } root:
                c.ShowEditor(UnityEditorLink.For(root));
                return;
            case "editor-close":
                c.ShowEditor(null);
                return;
            case "editor-pick" when c.Editor is { } l && (int?)op["node"] is { } node:
                _ = l.PickAsync(node);
                return;
            case "editor-scene" when c.Editor is { } l && (string?)op["path"] is { } path:
                _ = l.OpenSceneAsync(path);
                return;
            case "editor-refresh":
                _ = c.Editor?.RefreshAsync();
                return;
            case "projects":
                c.Send(Projects());
                return;
            // the History page: past transcripts newest first (the whole corpus is read off the UI thread, cached per file)
            case "history":
                _past = await Task.Run(() => TokenChat.Core.Analytics.PastSessions.Load(RecentProjects.DefaultRoot));
                c.Send(History(_past));
                return;
            // a History row: the tab already holding it, else a read-only tab of its transcript; the page then shows it
            case "history-open" when OpenPast is { } openPast && (string?)op["sid"] is { Length: > 0 } sid:
                var past = Past(_past, sid);
                if (past is null)
                {
                    _past = await Task.Run(() => TokenChat.Core.Analytics.PastSessions.Load(RecentProjects.DefaultRoot));
                    past = Past(_past, sid);
                }
                if (past is null || openPast(past) is not { } shown) { c.Send(new JsonObject { ["type"] = "error", ["text"] = "that session's transcript is gone" }); return; }
                c.ShowEditor(null);
                c.Send(new JsonObject { ["type"] = "opened", ["tab"] = TabId(shown) });
                c.Show(shown, TabId(shown));
                c.Send(TabList());
                return;
            // the organogram: sent now and again on each sidebar refresh it changes, until org-close
            case "org":
                c.Org = op["expanded"] is JsonArray ex
                    ? new HashSet<string>(ex.Select(k => (string?)k).OfType<string>(), StringComparer.OrdinalIgnoreCase)
                    : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                c.LastOrg = null;
                PushOrg(c);
                return;
            case "org-close":
                (c.Org, c.LastOrg) = (null, null);
                c.Peek.Clear();
                return;
            // the phone's limit alert: switch to another signed-in plan account, as a header click does
            case "swap" when (string?)op["n"] is { } n:
                if (Side?.Usage.Accounts.FirstOrDefault(a => a.N == n) is not { Active: false })
                { c.Send(new JsonObject { ["type"] = "error", ["text"] = $"account {n} is not a spare account" }); return; }
                var swapError = await SessionControl.SwitchAccountAsync(n);
                if (swapError is null) SessionTab.Feed.Value.Soon();
                c.Send(new JsonObject { ["type"] = "swapped", ["n"] = n, ["error"] = swapError });
                return;
            // a new session in one of the recent folders (only those: the page cannot name an arbitrary path),
            // on the sidebar's defaults unless the page picked; the page then shows it
            case "new" when NewSession is { } open && (string?)op["dir"] is { } dir:
                var known = RecentProjects.Load(RecentProjects.DefaultRoot, 30)
                    .FirstOrDefault(p => string.Equals(p.Path, dir, StringComparison.OrdinalIgnoreCase));
                if (known is null) { c.Send(new JsonObject { ["type"] = "error", ["text"] = "not a recent project" }); return; }
                var prompt = (string?)op["prompt"] is { Length: > 0 } t ? t : null;
                var made = open(known.Path, prompt, Pick((string?)op["model"]), Pick((string?)op["effort"]));
                c.ShowEditor(null);
                c.Send(new JsonObject { ["type"] = "opened", ["tab"] = TabId(made) });
                c.Show(made, TabId(made));
                c.Send(TabList());
                return;
        }
        SessionTab? tab;
        TranscriptItem? item;
        if ((int?)op["aid"] is { } aid)
        {
            // a card from the attention feed: its tab need not be the one this connection shows
            if (!_byAid.TryGetValue(aid, out var hit)) { c.Send(new JsonObject { ["type"] = "error", ["text"] = "already answered", ["aid"] = aid }); return; }
            (tab, item) = hit;
        }
        else
        {
            tab = _tabIds.FirstOrDefault(p => p.Value == (int?)op["tab"]).Key;
            item = op["id"] is { } id ? c.View?.Find((int)id) : null;
        }
        if (tab is null || !tabs.Contains(tab)) return;
        try
        {
            switch ((string?)op["op"])
            {
                case "select":
                    c.ShowEditor(null);
                    c.Show(tab, TabId(tab));
                    break;
                case "send" when op["files"] is JsonArray { Count: > 0 } files:
                    await tab.SendAsync((string?)op["text"] ?? "", [.. files.OfType<JsonObject>().Select(f => AttachmentLoader.FromBytes(
                        (string?)f["name"] ?? "file", (string?)f["mime"], Convert.FromBase64String((string?)f["b64"] ?? "")))]);
                    break;
                case "send" when (string?)op["text"] is { Length: > 0 } text:
                    await tab.SendAsync(text);
                    break;
                case "stop":
                    await tab.InterruptAsync();
                    break;
                // the phone's Rename: pins the title (Haiku stops retitling); the sidebar saves it by sid
                case "rename" when ((string?)op["title"])?.Trim() is { Length: > 0 } title:
                    tab.Rename(title.Length > 80 ? title[..80] : title);
                    break;
                // the phone's Close: as the sidebar row's close button (the process goes)
                case "close" when CloseTab is { } close:
                    close(tab);
                    break;
                case "permission" when item is PermissionItem p && Enum.TryParse<PermissionState>((string?)op["decision"], out var d):
                    await tab.DecideAsync(p, d);
                    break;
                case "card" when item is CardItem card && (string?)op["key"] is { } key:
                    await tab.ActAsync(card, key);
                    break;
                case "answer" when item is QuestionItem q && op["answers"] is JsonObject given:
                    q.Show(given.ToDictionary(kv => kv.Key, kv => (string?)kv.Value ?? ""));
                    await tab.AnswerAsync(q);
                    break;
                case "decline" when item is QuestionItem q:
                    await tab.DeclineAsync(q);
                    break;
            }
        }
        catch (Exception ex) { c.Send(new JsonObject { ["type"] = "error", ["text"] = ex.Message }); }
    }

    string? _lastTabs;

    void Tick()
    {
        var list = TabList();
        var json = list.ToJsonString();
        var tabsChanged = json != _lastTabs;
        _lastTabs = json;
        var attention = Attention();
        var attJson = attention.ToJsonString();
        var attChanged = attJson != _lastAttention;
        _lastAttention = attJson;
        _attention = attention;
        var turns = Turns();
        foreach (var c in _clients)
        {
            if (tabsChanged) c.Send(list);
            if (attChanged) c.Send(attention);
            foreach (var ev in turns) c.Send(ev);
            if (c.Tab is { } t && !tabs.Contains(t)) c.Show(null, 0);
            if (c.View?.Flush() is { } patch) c.Send(patch);
            if (c.EditorPatch() is { } ed) c.Send(ed);
        }
    }

    /// <summary>The window's sidebar, set once it exists: the page draws the same rows from it.</summary>
    public Sidebar? Side
    {
        get => _side;
        set
        {
            if (_side is not null) _side.Refreshed -= PushOrgs;
            _side = value;
            if (value is not null) value.Refreshed += PushOrgs;
        }
    }
    Sidebar? _side;

    void PushOrgs() { foreach (var c in _clients) if (c.Org is not null) PushOrg(c); }

    /// <summary>The organogram as a tree for the app to draw as a list (a phone has no width for the desktop's columns);
    /// sent only when it changed for that client.</summary>
    void PushOrg(Client c)
    {
        if (Side is null || c.Org is null) return;
        // the organogram moved into the sidebar rows (SideRows: task line, needs, queued and done tasks per project); the
        // Manager section keeps the manager card (for its chat) and the board's task table. "projects" stays, empty.
        JsonObject? manager = Side.Manager() is var (mt, _, _, needs) ? new JsonObject
        {
            ["key"] = "manager", ["kind"] = "manager", ["title"] = mt.DisplayTitle, ["sub"] = "",
            ["status"] = needs ? "waiting" : mt.State == "working" ? "running" : mt.Exited ? "exited" : "idle",
            ["accent"] = needs ? "yellow" : "green", ["tab"] = TabId(mt), ["children"] = new JsonArray(),
        } : null;
        var msg = new JsonObject
        {
            ["type"] = "org", ["header"] = "",
            ["manager"] = manager,
            ["projects"] = new JsonArray(),
            // the Manager section's task table (BoardQueue.Board): open tasks of every project, today's finished ones
            ["tasks"] = new JsonArray([.. BoardQueue.Board().Select(t => (JsonNode)new JsonObject
            {
                ["id"] = t.Id, ["project"] = t.Project, ["title"] = t.Title, ["state"] = t.State, ["owner"] = t.Owner,
                ["age"] = BoardQueue.Age(t.Updated, DateTime.Now), ["blockedBy"] = string.Join(", ", t.BlockedBy), ["needs"] = t.NeedsUser,
                // the caret's brief / plan / summary, each cut at 4k chars to bound the payload
                ["brief"] = Cut(t.Brief), ["plan"] = Cut(t.Plan), ["summary"] = Cut(t.Summary),
            })]),
        };
        var json = msg.ToJsonString();
        if (json == c.LastOrg) return;
        c.LastOrg = json;
        c.Send(msg);
    }

    static string Cut(string s) => s.Length <= 4000 ? s : s[..4000] + "…";

    static string? Hex(Brush? b) => b is SolidColorBrush s
        ? (s.Color.A == 255 ? $"#{s.Color.R:X2}{s.Color.G:X2}{s.Color.B:X2}" : $"#{s.Color.R:X2}{s.Color.G:X2}{s.Color.B:X2}{s.Color.A:X2}")
        : null;

    /// <summary>The sidebar's rows as SidebarView draws them: group headers, then each session with the widget's figures.
    /// Rows of this window carry the page's tab id, so a click selects that tab.</summary>
    JsonArray SideRows()
    {
        var list = new JsonArray();
        if (Side is null) return list;
        const double spendWidth = 66;   // the spend bar's width in SidebarView, which the tick margins are laid against
        foreach (var it in Side.Items)
        {
            if (it.IsHeader)
            {
                // a project group's board tasks: queued ones and today's finished ones; the app folds them under the group
                var queued = it.Named ? [] : BoardQueue.For(it.Name);
                var done = it.Named ? [] : BoardQueue.Board().Where(b => b.State == "completed" && string.Equals(b.Project, it.Name, StringComparison.OrdinalIgnoreCase));
                static JsonNode Brief(string id, string title, string state) => new JsonObject { ["id"] = id, ["title"] = title, ["state"] = state };
                list.Add(new JsonObject { ["h"] = true, ["name"] = it.Name, ["color"] = Hex(it.ProjectBrush), ["count"] = it.Count,
                                          ["folded"] = it.Folded, ["state"] = it.State,
                                          ["queued"] = new JsonArray([.. queued.Select(q => Brief(q.Id, q.Title, q.State))]),
                                          ["done"] = new JsonArray([.. done.Select(b => Brief(b.Id, b.Title, b.State))]) });
                continue;
            }
            var o = new JsonObject
            {
                ["tab"] = it.Tab is { } t ? TabId(t) : null, ["here"] = it.Here, ["name"] = it.Name, ["arrow"] = it.Arrow,
                ["project"] = it.Project, ["color"] = Hex(it.ProjectBrush), ["state"] = it.State, ["depth"] = it.Depth,
                ["master"] = it.IsMaster, ["masterSummary"] = it.MasterSummary, ["delegate"] = it.DelegateState,
                ["reported"] = it.Reported, ["children"] = it.HasChildren ? it.ChildLabel : null, ["unity"] = it.UnityRoot,
                // the manager's words for a worker tab (tabs.json): board task · status · doing, and what it needs from you
                ["task"] = it.HasTask ? it.TaskLine : null, ["needs"] = it.HasNeeds ? it.NeedsUser : null,
                // tab_health.py's state via tabs.json ("warm" | "cold" | "cold (small)" | "blocked" | "cold+blocked" | "gone"),
                // its label ("warm 42m", "?" when over an hour old) and whether the user should /exit it
                ["health"] = it.Worker?.Health?.State, ["healthLabel"] = it.HasHealth ? it.HealthLabel : null,
                ["exit"] = it.MustExit ? true : null,
            };
            if (it.Row is { } r)
                o["row"] = new JsonObject
                {
                    ["mark"] = r.Mark, ["markC"] = Hex(r.MarkBrush), ["ctx"] = r.Ctx, ["ctxC"] = Hex(r.CtxBrush),
                    ["clock"] = r.Clock, ["clockC"] = Hex(r.ClockBrush), ["cold"] = r.Cold,
                    ["spark"] = new JsonArray([.. r.Spark.Select(b => (JsonNode)new JsonArray(b.Width, b.Height, Hex(b.Fill)))]),
                    ["growth"] = r.Growth, ["growthC"] = Hex(r.GrowthBrush), ["heat"] = r.Heat, ["heatC"] = Hex(r.HeatBrush),
                    ["cycles"] = r.Cycles, ["pokes"] = r.Pokes, ["parked"] = r.Parked, ["parkedC"] = Hex(r.ParkedBrush),
                    ["marksLeft"] = r.MarksLeft, ["marksSpent"] = r.MarksSpent, ["blocked"] = r.Blocked, ["hasState"] = r.HasState,
                    ["model"] = r.Model, ["effort"] = r.Effort, ["effortC"] = Hex(r.EffortBrush),
                    ["spend"] = r.Spend, ["spendC"] = Hex(r.SpendBrush), ["spendFill"] = r.SpendFill,
                    ["ticks"] = new JsonArray(
                        new JsonArray(FooterRow.TickOkAt.Left / spendWidth, r.TickOk),
                        new JsonArray(FooterRow.TickWatchAt.Left / spendWidth, r.TickWatch),
                        new JsonArray(FooterRow.TickHeavyAt.Left / spendWidth, r.TickHeavy)),
                    ["grades"] = new JsonArray([.. r.Grades.Select(g => (JsonNode)new JsonArray(g.Letter, Hex(g.Fill)))]),
                };
            list.Add(o);
        }
        return list;
    }

    /// <summary>The sidebar header's plan limits, active account first: per window the fill 0-1, colour, "42%" and "3h37m".</summary>
    JsonArray UsageRows()
    {
        static JsonObject G(LimitGauge g) => new() { ["fill"] = g.Fill, ["color"] = Hex(g.Brush), ["pct"] = g.Pct, ["in"] = g.ResetsIn };
        return new JsonArray([.. (Side?.Usage.Accounts ?? []).Select(a => (JsonNode)new JsonObject
        {
            ["active"] = a.Active, ["n"] = a.N, ["email"] = a.Email, ["name"] = a.Name, ["five"] = G(a.FiveHour), ["seven"] = G(a.SevenDay),
        })]);
    }

    JsonObject TabList() => new()
    {
        ["type"] = "tabs",
        ["side"] = SideRows(),
        ["usage"] = UsageRows(),
        ["tabs"] = new JsonArray([.. tabs.Select(t => (JsonNode)new JsonObject
        {
            ["id"] = TabId(t), ["title"] = t.DisplayTitle, ["project"] = t.ProjectKey,
            ["color"] = t.ProjectBrush is SolidColorBrush b ? $"#{b.Color.R:X2}{b.Color.G:X2}{b.Color.B:X2}" : null,
            ["state"] = t.State, ["status"] = t.Status, ["waiting"] = t.Waiting, ["ready"] = t.IsReady,
            ["step"] = t.State == "working" ? RemoteProjection.Step(t.Transcript.Items) : null,
            ["sid"] = t.SessionId, ["last"] = t.LastActivityUtc.ToString("o"),
            ["snippet"] = RemoteProjection.Snippet(t.Transcript.Items), ["pinned"] = t.TitlePinned, ["readOnly"] = t.IsViewOnly,
            // the manager tab's worker strip, for a phone/web strip to draw; null on every other tab
            ["workers"] = t.HasWorkers ? new JsonArray([.. t.Workers.Select(w => (JsonNode)new JsonObject
            {
                ["name"] = w.Name, ["project"] = w.Project, ["task"] = w.Task, ["doing"] = w.Doing, ["needs"] = w.NeedsUser,
                ["state"] = w.State, ["status"] = w.Status, ["ctx"] = w.Ctx, ["tab"] = w.Tab is { } wt ? TabId(wt) : null,
                ["health"] = w.Health?.State, ["healthLabel"] = w.Health?.Label, ["cacheLeft"] = w.Health?.CacheLeft,
                ["exit"] = w.Health?.MustExit == true ? true : null,
            })]) : null,
            ["workersAge"] = t.HasWorkers ? t.WorkersAge : null,
            // the manager tab: the phone leaves it out of Sessions and shows these on its Manager item instead
            ["manager"] = t.IsManager,
        })]),
        ["managerInfo"] = Side?.Manager() is var (mt, ctx, cache, needs)
            ? new JsonObject { ["tab"] = TabId(mt), ["state"] = needs ? "waiting" : mt.State, ["needs"] = needs, ["ctx"] = (int)ctx, ["cache"] = cache }
            : null,
    };

    JsonObject Hello() => new()
    {
        ["type"] = "hello", ["name"] = Environment.MachineName,
        ["version"] = typeof(RemoteServer).Assembly.GetName().Version?.ToString(),
        ["hosts"] = new JsonArray([.. Urls().Select(u => (JsonNode)u)]),
        ["app"] = ApkVersion(),
    };

    /// <summary>Every tab's pending permission and question cards, each under a server-wide <c>aid</c> that the
    /// permission, answer and decline ops take in place of a tab and row id. Ids stay while the card is pending.</summary>
    JsonObject Attention()
    {
        var pending = new JsonArray();
        var live = new HashSet<TranscriptItem>();
        foreach (var t in tabs)
            foreach (var item in t.Transcript.PendingPrompts)
            {
                if (RemoteProjection.Prompt(item) is not { } o) continue;
                live.Add(item);
                if (!_aids.TryGetValue(item, out var aid)) { _aids[item] = aid = ++_nextAid; _byAid[aid] = (t, item); }
                o["aid"] = aid;
                o["tab"] = TabId(t);
                o["title"] = t.DisplayTitle;
                o["project"] = t.ProjectKey;
                o["color"] = Hex(t.ProjectBrush);
                pending.Add(o);
            }
        foreach (var gone in _aids.Keys.Where(i => !live.Contains(i)).ToList())
        {
            _byAid.Remove(_aids[gone]);
            _aids.Remove(gone);
        }
        return new JsonObject { ["type"] = "attention", ["pending"] = pending };
    }

    /// <summary>A turn that ended since the last tick (working, then idle): the app's "turn finished" notification,
    /// with the reply's opening as its text.</summary>
    List<JsonObject> Turns()
    {
        var ended = new List<JsonObject>();
        foreach (var t in tabs)
        {
            var was = _lastState.GetValueOrDefault(t);
            _lastState[t] = t.State;
            if (was != "working" || t.State != "idle") continue;
            var text = t.Items.OfType<AssistantTextItem>().LastOrDefault()?.Text ?? "";
            ended.Add(new JsonObject
            {
                ["type"] = "turn", ["tab"] = TabId(t), ["title"] = t.DisplayTitle, ["project"] = t.ProjectKey,
                ["snippet"] = text.Length > 200 ? text[..200] + "…" : text,
                ["error"] = t.Items.OfType<TurnItem>().LastOrDefault()?.IsError ?? false,
            });
        }
        foreach (var gone in _lastState.Keys.Where(k => !tabs.Contains(k)).ToList()) _lastState.Remove(gone);
        return ended;
    }

    /// <summary>Opens a session (folder, first prompt, model, effort) in the window and returns its tab; set by the window.</summary>
    public Func<string, string?, string?, string?, SessionTab>? NewSession { get; set; }
    /// <summary>The window's close for a session row, set by MainWindow.</summary>
    public Action<SessionTab>? CloseTab { get; set; }
    /// <summary>The window's open for a History row (the tab holding it, else a read-only one), set by MainWindow.</summary>
    public Func<TokenChat.Core.Analytics.PastSession, SessionTab?>? OpenPast { get; set; }

    List<TokenChat.Core.Analytics.PastSession>? _past;
    const int HistoryMax = 400;

    static TokenChat.Core.Analytics.PastSession? Past(List<TokenChat.Core.Analytics.PastSession>? all, string sid) =>
        all?.FirstOrDefault(p => string.Equals(p.SessionId, sid, StringComparison.OrdinalIgnoreCase));

    JsonObject History(List<TokenChat.Core.Analytics.PastSession> all) => new()
    {
        ["type"] = "history",
        ["total"] = all.Count,
        ["items"] = new JsonArray([.. all.Take(HistoryMax).Select(p => (JsonNode)new JsonObject
        {
            ["sid"] = p.SessionId, ["title"] = p.Heading, ["project"] = p.Project, ["cwd"] = p.Cwd,
            ["when"] = p.LastWriteUtc.ToString("o"), ["cycles"] = p.Cycles, ["cost"] = Math.Round(p.CostUsd, 2),
            ["tokenchat"] = p.TokenChat,
            ["open"] = tabs.Any(t => string.Equals(t.SessionId, p.SessionId, StringComparison.OrdinalIgnoreCase)),
        })]),
    };

    /// <summary>One message to every connected phone (the auto-switch's "swapped"). UI thread.</summary>
    public void Broadcast(JsonObject message) { foreach (var c in _clients) c.Send(message); }

    static string? Pick(string? v) => v is { Length: > 0 and < 40 } && v.All(ch => char.IsLetterOrDigit(ch) || ch is '-' or '.' or '[' or ']') ? v : null;

    JsonObject Projects() => new()
    {
        ["type"] = "projects",
        ["model"] = Side?.Defaults.Model, ["effort"] = Side?.Defaults.Effort,
        ["items"] = new JsonArray([.. RecentProjects.Load(RecentProjects.DefaultRoot, 30).Select(p => (JsonNode)new JsonObject
        {
            ["path"] = p.Path, ["name"] = p.Name, ["used"] = p.LastUsedUtc.ToString("o"),
        })]),
    };

    int TabId(SessionTab t) => _tabIds.TryGetValue(t, out var id) ? id : _tabIds[t] = ++_nextTab;

    /// <summary>One connected page: the tab it shows, that tab's projection, and its outgoing queue.</summary>
    sealed class Client(WebSocket ws)
    {
        readonly Channel<string> _out = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
        public SessionTab? Tab { get; private set; }
        public RemoteProjection? View { get; private set; }

        public void Show(SessionTab? tab, int id)
        {
            View?.Dispose();
            (Tab, View) = (tab, tab is null ? null : new RemoteProjection(tab.Items));
            if (View is { } v)
            {
                var snap = v.Snapshot();
                snap["tab"] = id;
                Send(snap);
            }
        }

        public void Send(JsonObject msg) => _out.Writer.TryWrite(msg.ToJsonString());

        /// <summary>Non-null while the app shows the organogram: the card keys whose read comments it has open.</summary>
        public HashSet<string>? Org { get; set; }
        public string? LastOrg { get; set; }
        /// <summary>Session cards whose queued board tasks the app shows under them.</summary>
        public HashSet<string> Peek { get; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The Editor this page shows, if any; it watches the link while open.</summary>
        public UnityEditorLink? Editor { get; private set; }
        int _edStatus, _edImage, _edScene, _edInspect;

        public void ShowEditor(UnityEditorLink? link)
        {
            if (Editor == link) return;
            Editor?.Unwatch(this);
            Editor = link;
            _edStatus = _edImage = _edScene = _edInspect = -1;
            link?.Watch(this);
        }

        /// <summary>The parts of the Editor that moved since the last send; the hierarchy only when its nodes changed.</summary>
        public JsonObject? EditorPatch()
        {
            if (Editor is not { } l) return null;
            var m = new JsonObject { ["type"] = "editor", ["root"] = l.Root, ["name"] = l.Name };
            var any = false;
            if (l.StatusVersion != _edStatus) { _edStatus = l.StatusVersion; m["status"] = l.Status; m["busy"] = l.Busy; any = true; }
            if (l.ImageVersion != _edImage && l.ImageVersion > 0) { _edImage = l.ImageVersion; m["img"] = $"/editor/{l.Id}.png?v={l.ImageVersion}"; any = true; }
            if (l.SceneVersion != _edScene && l.Scene is { } sc) { _edScene = l.SceneVersion; m["nodes"] = sc["nodes"]?.DeepClone(); m["picked"] = l.Picked;
                m["scenes"] = l.NeedsScene ? sc["scenes"]?.DeepClone() : null; any = true; }
            if (l.InspectVersion != _edInspect && l.Inspected is { } ins) { _edInspect = l.InspectVersion; m["insp"] = ins.DeepClone(); any = true; }
            return any ? m : null;
        }

        public void Close()
        {
            ShowEditor(null);
            View?.Dispose();
            View = null;
            _out.Writer.TryComplete();
        }

        public async Task PumpAsync()
        {
            try
            {
                await foreach (var s in _out.Reader.ReadAllAsync())
                    await ws.SendAsync(Encoding.UTF8.GetBytes(s), WebSocketMessageType.Text, true, CancellationToken.None);
            }
            catch (Exception ex) when (ex is WebSocketException or ObjectDisposedException) { }
        }
    }
}
