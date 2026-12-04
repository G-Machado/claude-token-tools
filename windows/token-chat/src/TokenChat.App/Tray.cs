using System.Drawing;
using System.Windows;
using System.Windows.Forms;
using TokenChat.Core;

namespace TokenChat.App;

/// <summary>The tray icon: the app's notifications land here, and a click brings the window back. Closing the window
/// still quits; the icon goes with it.</summary>
sealed class Tray : IDisposable
{
    readonly NotifyIcon _icon;
    readonly Window _window;
    readonly Alerts _alerts = new();

    readonly ToolStripMenuItem _remote = new("Remote access: off");
    readonly ToolStripMenuItem _pair = new("Pair a phone…");
    readonly ToolStripMenuItem _awake = new("Keep PC awake while remote is on");

    Action? _click;

    public Tray(Window window, RemoteServer remote, Updater updater, AutoSwitcher autoSwitch)
    {
        _window = window;
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open TokenChat", null, (_, _) => Bring());
        // the auto-switch's off switch; the threshold lives in ~/.claude/tokenchat-autoswap.json
        var auto = new ToolStripMenuItem($"Auto-switch account at {autoSwitch.Settings.Pct:0}% of 5h")
            { Checked = autoSwitch.Settings.On, CheckOnClick = true };
        auto.CheckedChanged += (_, _) => autoSwitch.SetOn(auto.Checked);
        menu.Opening += (_, _) =>
        {
            var s = AutoSwapSettings.Load();
            auto.Text = $"Auto-switch account at {s.Pct:0}% of 5h";
            if (auto.Checked != s.On) auto.Checked = s.On;
        };
        menu.Items.Add(auto);
        autoSwitch.Notify += (title, text, warning) =>
        {
            _click = null;
            _icon!.ShowBalloonTip(15_000, title, text, warning ? ToolTipIcon.Warning : ToolTipIcon.Info);
        };
        // the page on the LAN: a click turns it on and shows where and the code; on, a click turns it off.
        // On or off is remembered, so a restart (the updater's too) brings it back for a phone away from home.
        var saved = RemoteSettings.Load();
        remote.KeepAwake = saved.Awake;
        _remote.Click += async (_, _) =>
        {
            if (remote.IsOn)
            {
                await remote.StopAsync();
                _remote.Text = "Remote access: off";
                _pair.Enabled = false;
                RemoteSettings.Save(false, remote.KeepAwake);
                return;
            }
            if (await StartRemote(remote)) ShowRemote(remote);
        };
        _pair.Enabled = false;
        _pair.Click += (_, _) => { if (remote.IsOn) PairWindow.ShowFor(remote, _window); };
        _awake.Checked = remote.KeepAwake;
        _awake.CheckOnClick = true;
        _awake.CheckedChanged += (_, _) => { remote.KeepAwake = _awake.Checked; RemoteSettings.Save(remote.IsOn, remote.KeepAwake); };
        remote.CodeChanged += () => { if (remote.IsOn) ShowRemote(remote, quiet: true); };
        menu.Items.Add(_remote);
        menu.Items.Add(_pair);
        menu.Items.Add(_awake);
        if (saved.On)
            window.Dispatcher.BeginInvoke(async () => { if (await StartRemote(remote, quiet: true)) ShowRemote(remote, quiet: true); },
                                          System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        menu.Items.Add("Check for updates", null, (_, _) => _ = updater.CheckAsync(manual: true));
        menu.Items.Add("Restart TokenChat", null, (_, _) => updater.Restart());
        updater.Notify += (title, text, click) =>
        {
            _click = click;
            _icon!.ShowBalloonTip(15_000, title, text, ToolTipIcon.Info);
        };
        menu.Items.Add("Quit", null, (_, _) => _window.Close());
        _icon = new NotifyIcon
        {
            Icon = Environment.ProcessPath is { } exe ? Icon.ExtractAssociatedIcon(exe) : SystemIcons.Application,
            Text = "TokenChat",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) Bring(); };
        _icon.BalloonTipClicked += (_, _) =>
        {
            Bring();
            var click = _click;
            _click = null;
            click?.Invoke();
        };
        SessionTab.Feed.Value.Changed += OnFeed;
    }

    void OnFeed() => _window.Dispatcher.BeginInvoke(() =>
    {
        if (SessionTab.Feed.Value.Snapshot is not { } feed) return;
        // Windows shows one balloon at a time; the newest wins, so several at once go out as one
        var said = _alerts.Check(feed, DateTimeOffset.UtcNow);
        if (said.Count == 0) return;
        var title = said.Count == 1 ? said[0].Title : $"{said.Count} things need you";
        var text = said.Count == 1 ? said[0].Text : string.Join("\n", said.Select(s => s.Title));
        _click = null;
        _icon.ShowBalloonTip(10_000, title, text, ToolTipIcon.Warning);
    });

    /// <summary>Start the server and remember it is on. quiet: the restart path, where a failure (the port taken) is a
    /// balloon, not a dialog over a PC nobody is at.</summary>
    async Task<bool> StartRemote(RemoteServer remote, bool quiet = false)
    {
        try { await remote.StartAsync(); }
        catch (Exception ex)
        {
            if (quiet) _icon.ShowBalloonTip(15_000, "Remote access failed to start", ex.Message, ToolTipIcon.Error);
            else System.Windows.MessageBox.Show($"Remote access failed to start: {ex.Message}", "TokenChat");
            return false;
        }
        _pair.Enabled = true;
        RemoteSettings.Save(true, remote.KeepAwake);
        return true;
    }

    void ShowRemote(RemoteServer remote, bool quiet = false)
    {
        _remote.Text = $"Remote access: on · code {remote.Code} (click to stop)";
        if (!quiet) PairWindow.ShowFor(remote, _window);
    }

    void Bring()
    {
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Show();
        _window.Activate();
    }

    public void Dispose()
    {
        SessionTab.Feed.Value.Changed -= OnFeed;
        _icon.Visible = false;
        _icon.Dispose();
    }
}

/// <summary>Remote access on or off and keep-awake, across restarts: <c>~/.claude/tokenchat-remote.json</c>.</summary>
static class RemoteSettings
{
    static readonly string FilePath = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "tokenchat-remote.json");

    public static (bool On, bool Awake) Load()
    {
        try
        {
            var o = System.Text.Json.Nodes.JsonNode.Parse(System.IO.File.ReadAllText(FilePath));
            return ((bool?)o?["on"] ?? false, (bool?)o?["awake"] ?? true);
        }
        catch (Exception ex) when (ex is System.IO.IOException or System.Text.Json.JsonException or InvalidOperationException) { return (false, true); }
    }

    public static void Save(bool on, bool awake)
    {
        try { System.IO.File.WriteAllText(FilePath, new System.Text.Json.Nodes.JsonObject { ["on"] = on, ["awake"] = awake }.ToJsonString()); }
        catch (System.IO.IOException) { }
    }
}
