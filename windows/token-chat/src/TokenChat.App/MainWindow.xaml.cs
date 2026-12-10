using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using TokenChat.Core;
using TokenChat.Core.Transcript;

namespace TokenChat.App;

public partial class MainWindow : Window
{
    /// <summary>This window's sessions, in the sidebar's order: each after the last of its project.</summary>
    readonly ObservableCollection<SessionTab> _tabs = [];
    readonly Sidebar _sidebar;
    readonly ManagerHost _manager;
    readonly Updater _updater;
    // the session whose row the sidebar should select once its rebuild has the row (a new one is shown before that)
    SessionTab? _syncTo;
    bool _syncing;

    public MainWindow()
    {
        InitializeComponent();
        var remote = new RemoteServer(_tabs, Dispatcher);
        _updater = new Updater(this, _tabs, Snapshot);
        UpdatePill.DataContext = _updater;
        var autoSwitch = new AutoSwitcher(_tabs, Dispatcher) { Broadcast = remote.Broadcast };
        var tray = new Tray(this, remote, _updater, autoSwitch);
        Closed += (_, _) => { tray.Dispose(); _ = remote.StopAsync(); };
        _sidebar = new Sidebar(_tabs);
        remote.Side = _sidebar;
        remote.NewSession = (dir, prompt, model, effort) =>
        {
            var tab = Create(dir, null, false, model, effort, prompt);
            Show(tab);
            return tab;
        };
        remote.CloseTab = CloseSession;
        // a phone's History row: as the desktop's, the open tab or a read-only one (OpenPast shows it before its first await)
        remote.OpenPast = s =>
        {
            OpenPast(s, null);
            return _tabs.FirstOrDefault(t => string.Equals(t.SessionId, s.SessionId, StringComparison.OrdinalIgnoreCase));
        };
        // the pinned manager tab: opened in the background (selected only into an empty window), after the launch request,
        // so a restore's manager tab is found rather than doubled
        _manager = new ManagerHost(_tabs, (dir, prompt) =>
        {
            var tab = Create(dir, null, false, null, null, prompt);
            _tabs.Insert(0, tab);
            if (Current is null) Select(tab);
            _ = tab.StartAsync();
            return tab;
        }, CloseSession, text => Side.Say(text), Dispatcher);
        Loaded += (_, _) => Dispatcher.BeginInvoke(_manager.Start, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        Closed += (_, _) => _manager.Stop();
        // one manager, docked on the organogram page only: never the chat's tab as well
        _manager.TabChanged += DockManager;
        _sidebar.Refreshed += SyncSidebar;
        _sidebar.Refreshed += UpdateManagerPill;
        Side.List.ItemsSource = _sidebar.Items;
        Side.Model = _sidebar;
        Side.Usage.DataContext = _sidebar.Usage;
        Side.ParkedPane.DataContext = _sidebar;
        Side.OpenedParked += () => _ = _sidebar.RefreshParkedAsync();
        Side.Unpark += Unpark;
        // a row of this window shows its chat; a row elsewhere only opens to its controls
        // the plan's steps open under the chip, right-aligned so they stay inside the window
        PlanPopup.CustomPopupPlacementCallback = (popup, target, _) =>
            [new System.Windows.Controls.Primitives.CustomPopupPlacement(new System.Windows.Point(target.Width - popup.Width, target.Height + 4), System.Windows.Controls.Primitives.PopupPrimaryAxis.Horizontal)];
        Side.List.SelectionChanged += (_, _) =>
        {
            if (!_syncing && Side.List.SelectedItem is SidebarItem { Tab: { } tab }) Select(tab);
        };
        Side.NewSession += ShowStart;
        Side.ShowAnalytics += ShowAnalytics;
        Side.ShowOrg += ShowOrg;
        SessionView.TabNamedIn = text => _tabs.FirstOrDefault(t => t.DisplayTitle.Length >= 4 && text.Contains(t.DisplayTitle, StringComparison.OrdinalIgnoreCase));
        Side.ShowHistory += ShowHistory;
        History.Open += OpenPast;
        SessionTab.ResumeAsNew += ResumePast;
        Tasks.Bind(_sidebar);
        Side.OpenEditor += ShowEditor;
        Side.CloseSession += t =>
        {
            if (_manager.Holds(t) && MessageBox.Show(this, "Close the manager? It will not reopen until TokenChat restarts.",
                    "token-chat", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            CloseSession(t);
        };
        SessionTab.ShowRequested += t => { if (_tabs.Contains(t)) Select(t); };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && TasksOverlay.Visibility == Visibility.Visible && _manager.Tab is not null)
            {
                ShowTasks(false);
                e.Handled = true;
                return;
            }
            // ctrl+tab as the tab strip had it: the next session of this window, with shift the one before
            if (e.Key != Key.Tab || (Keyboard.Modifiers & ModifierKeys.Control) == 0 || _tabs.Count < 2 || Current is not { } now) return;
            var step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -1 : 1;
            Select(_tabs[(_tabs.IndexOf(now) + step + _tabs.Count) % _tabs.Count]);
            e.Handled = true;
        };
        Start.Chosen += Open;
        Start.Cancelled += () => Start.Visibility = Visibility.Collapsed;
        StateChanged += (_, _) =>
        {
            var max = WindowState == WindowState.Maximized;
            MaxGlyph.Content = max ? "❐" : "□";
            MaxGlyph.ToolTip = max ? "restore" : "maximise";
        };
        ShowStart();
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () => SelfTest.RunIfPending((dir, model, prompt) =>
        {
            var tab = Create(dir, null, false, model, null, prompt);
            Show(tab);
            return tab;
        }));
    }

    SessionTab? Current => Chat.Content as SessionTab;

    /// <summary>Shows a session's chat and selects its row.</summary>
    void Select(SessionTab tab)
    {
        // the manager's row, card, phone select or restore: its one place is the organogram page
        if (_manager.Holds(tab)) { ShowOrg(); return; }
        Chat.Content = tab;
        Start.Visibility = Visibility.Collapsed;
        Analytics.Visibility = Visibility.Collapsed;
        Editor.Visibility = Visibility.Collapsed;
        OrgPage.Visibility = Visibility.Collapsed;
        TasksPill.Visibility = Visibility.Collapsed;
        History.Visibility = Visibility.Collapsed;
        Chat.Visibility = Visibility.Visible;
        Side.AnalyticsRow.IsChecked = false;
        Side.OrgRow.IsChecked = false;
        Side.HistoryRow.IsChecked = false;
        _syncTo = tab;
        SyncSidebar();
    }

    /// <summary>The analytics row: no session row stays selected, so clicking the one that was showing goes back to it.</summary>
    void ShowAnalytics()
    {
        Side.AnalyticsRow.IsChecked = true;
        Side.OrgRow.IsChecked = false;
        Side.HistoryRow.IsChecked = false;
        History.Visibility = Visibility.Collapsed;
        Analytics.Visibility = Visibility.Visible;
        Editor.Visibility = Visibility.Collapsed;
        OrgPage.Visibility = Visibility.Collapsed;
        TasksPill.Visibility = Visibility.Collapsed;
        Chat.Visibility = Visibility.Collapsed; // the view has no ground of its own: the chat would show through
        Start.Visibility = Visibility.Collapsed;
        _syncTo = null;
        _syncing = true;
        Side.List.SelectedItem = null;
        _syncing = false;
    }

    /// <summary>A Unity row's glyph: that project's Editor in place of the chat; no row stays selected, like analytics.</summary>
    void ShowEditor(string root)
    {
        Editor.Show(UnityEditorLink.For(root));
        Editor.Visibility = Visibility.Visible;
        Chat.Visibility = Visibility.Collapsed;
        Analytics.Visibility = Visibility.Collapsed;
        History.Visibility = Visibility.Collapsed;
        Side.HistoryRow.IsChecked = false;
        OrgPage.Visibility = Visibility.Collapsed;
        TasksPill.Visibility = Visibility.Collapsed;
        Start.Visibility = Visibility.Collapsed;
        Side.AnalyticsRow.IsChecked = false;
        Side.OrgRow.IsChecked = false;
        _syncTo = null;
        _syncing = true;
        Side.List.SelectedItem = null;
        _syncing = false;
    }

    /// <summary>The history row: like analytics, no session row stays selected; the list is re-read each time.</summary>
    void ShowHistory()
    {
        Side.HistoryRow.IsChecked = true;
        Side.AnalyticsRow.IsChecked = false;
        Side.OrgRow.IsChecked = false;
        History.Visibility = Visibility.Visible;
        OrgPage.Visibility = Visibility.Collapsed;
        TasksPill.Visibility = Visibility.Collapsed;
        Analytics.Visibility = Visibility.Collapsed;
        Editor.Visibility = Visibility.Collapsed;
        Chat.Visibility = Visibility.Collapsed;
        Start.Visibility = Visibility.Collapsed;
        _syncTo = null;
        _syncing = true;
        Side.List.SelectedItem = null;
        _syncing = false;
        History.Refresh();
    }

    /// <summary>A History row: the tab already holding that session if there is one, else a read-only tab of its
    /// transcript that never starts claude.</summary>
    async void OpenPast(TokenChat.Core.Analytics.PastSession s, TokenChat.Core.Analytics.SearchHit? hit)
    {
        Task filled;
        SessionTab tab;
        if (_tabs.FirstOrDefault(t => t.SessionId == s.SessionId) is { } open)
        {
            Select(open);
            filled = Task.CompletedTask;
            if (hit is null) return;
            tab = open;
        }
        else
        {
            tab = new SessionTab(new LaunchOptions { WorkingDirectory = s.Cwd ?? Path.GetDirectoryName(s.Path)!, ResumeSessionId = s.SessionId },
                viewOnly: true);
            filled = AddHistory(tab, s.SessionId, tab.Options.WorkingDirectory, "transcript");
            Show(tab);
            if (hit is null) return;
        }
        // an open tab's fold may still be reading
        var segment = tab.Items.OfType<SegmentItem>().FirstOrDefault(x => x.SessionId == s.SessionId);
        await filled;
        while (segment is { State: "reading" }) await Task.Delay(100);
        if (segment is not null && SearchTarget(segment, hit) is { } row) tab.Reveal(segment, row);
    }

    /// <summary>A hit's row in its fold: the turn's prompt, or that turn's reply text that holds the match.</summary>
    static TranscriptItem? SearchTarget(SegmentItem segment, TokenChat.Core.Analytics.SearchHit hit)
    {
        var items = segment.Items;
        var start = 0;
        if (hit.Turn >= 0)
        {
            var prompt = items.OfType<UserItem>().ElementAtOrDefault(hit.Turn);
            if (prompt is null) return null;
            if (!hit.Assistant) return prompt;
            start = items.IndexOf(prompt) + 1;
        }
        var needle = hit.Query;
        for (var i = start; i < items.Count && items[i] is not UserItem; i++)
            if (items[i] is AssistantTextItem a && a.Text.Contains(needle, StringComparison.OrdinalIgnoreCase)) return a;
        return items.Count > 0 ? items[Math.Max(0, start - 1)] : null;
    }

    /// <summary>A read-only tab's Resume: the session opens live in its place.</summary>
    void ResumePast(SessionTab past)
    {
        if (past.SessionId is not { } sid) return;
        var dir = past.Options.WorkingDirectory;
        if (!Directory.Exists(dir)) { Side.Say($"{Path.GetFileName(dir)}: the folder is gone, cannot resume"); return; }
        CloseSession(past);
        Open(dir, sid, false, null, null, null);
    }

    /// <summary>The MANAGER pill carries the manager tab's info now that it has no row: a state dot, context and cache
    /// life, "needs you" in yellow while it waits on the user. A click still opens the page with its chat.</summary>
    void UpdateManagerPill()
    {
        if (_sidebar?.Manager() is not var (tab, ctx, cache, needs))
        {
            ManagerPill.Content = "MANAGER";
            ManagerPill.ClearValue(ForegroundProperty);
            ManagerPill.ToolTip = "the Manager: the board's task table and the manager chat (no manager tab open)";
            ManagerDot.Visibility = Visibility.Collapsed;
            Side.OrgRow.Content = "Manager";
            Side.OrgRow.ClearValue(ForegroundProperty);
            return;
        }
        var badge = ManagerTab.Badge(ctx, cache);
        ManagerPill.Content = "MANAGER" + (needs ? " · NEEDS YOU" : "") + (badge.Length > 0 ? " · " + badge : "");
        if (needs) ManagerPill.SetResourceReference(ForegroundProperty, "Yellow");
        else ManagerPill.ClearValue(ForegroundProperty);
        ManagerPill.ToolTip = $"the Manager ({tab.DisplayTitle}): {(needs ? "waiting on you" : tab.State)}"
            + (ctx > 0 ? $" · context {ctx:0}k" : "") + (cache >= 0 ? $" · cache {cache} min left" : "")
            + " · click: the task table and its chat";
        // the manager on top of the sidebar: its row says the same as the pill
        Side.OrgRow.Content = "Manager" + (needs ? " · needs you" : tab.State == "working" ? " · working" : "") + (badge.Length > 0 ? "   " + badge : "");
        if (needs) Side.OrgRow.SetResourceReference(ForegroundProperty, "Yellow");
        else Side.OrgRow.SetResourceReference(ForegroundProperty, "Text");
        ManagerDot.Visibility = Visibility.Visible;
        ManagerDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, needs ? "Yellow" : tab.State switch
        {
            "working" => "Blue", "exited" => "Faint", _ => "Green",
        });
    }

    /// <summary>The organogram row: like analytics, no session row stays selected.</summary>
    void OnManagerPill(object sender, RoutedEventArgs e) => ShowOrg();

    void ShowOrg()
    {
        Side.OrgRow.IsChecked = true;
        Side.AnalyticsRow.IsChecked = false;
        Side.HistoryRow.IsChecked = false;
        History.Visibility = Visibility.Collapsed;
        OrgPage.Visibility = Visibility.Visible;
        TasksPill.Visibility = Visibility.Visible;
        Analytics.Visibility = Visibility.Collapsed;
        Editor.Visibility = Visibility.Collapsed;
        Chat.Visibility = Visibility.Collapsed;
        Start.Visibility = Visibility.Collapsed;
        _syncTo = null;
        _syncing = true;
        Side.List.SelectedItem = null;
        _syncing = false;
        DockManager();
    }

    /// <summary>The board's task pop-up over the manager chat; it cannot close while there is no manager to show.</summary>
    void ShowTasks(bool show)
    {
        if (!show && _manager.Tab is null) return;
        TasksOverlay.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        TasksDim.Background = _manager.Tab is null ? System.Windows.Media.Brushes.Transparent
            : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0x99, 0, 0, 0));
    }

    void OnTasksPill(object sender, RoutedEventArgs e)
    {
        if (OrgPage.Visibility != Visibility.Visible) ShowOrg();
        ShowTasks(TasksOverlay.Visibility != Visibility.Visible);
    }

    void OnTasksDim(object sender, System.Windows.Input.MouseButtonEventArgs e) => ShowTasks(false);

    /// <summary>The manager tab into the Manager page (full height). With none, the task pop-up stays open over the empty page.
    /// A manager the chat was showing (a reopen selected into an empty window, a restore, a handoff's heir) moves here.</summary>
    void DockManager()
    {
        var m = _manager.Tab;
        if (ManagerChat.Content != m) ManagerChat.Content = m;
        ShowTasks(m is null || TasksOverlay.Visibility == Visibility.Visible);
        if (m is null || Chat.Content != m) return;
        var shown = Chat.Visibility == Visibility.Visible;
        Chat.Content = _tabs.FirstOrDefault(t => t != m && !t.HandedOff);
        if (shown) ShowOrg();
    }

    void SyncSidebar()
    {
        if (_syncTo is not { } tab || _sidebar is null) return;
        // its group folded: unfolding refreshes, and that refresh syncs it
        if (_sidebar.Items.FirstOrDefault(i => i.Tab == tab) is not { } item) { _sidebar.Unfold(tab); return; }
        _syncTo = null;
        _syncing = true;
        Side.List.SelectedItem = item;
        _syncing = false;
    }

    /// <summary>--model from the command line, for every session this window opens.</summary>
    public string? Model { get; set; }

    public bool Lite { set => Side.LiteBox.IsChecked = value; }

    void OnMasterPill(object sender, RoutedEventArgs e)
    {
        if (Chat.Content is SessionTab t) t.SetMaster(!t.IsMaster);
    }

    void OnLivePill(object sender, RoutedEventArgs e)
    {
        if (Chat.Content is SessionTab t) t.SetLive(!t.IsLive);
    }

    void OnMinimise(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    void OnMaximise(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    void OnClose(object sender, RoutedEventArgs e) => Close();

    /// <summary>A launch, this process's or one forwarded by a later launch: come to the front, then show the session
    /// already open here, or open one. A poke goes to its session without raising the window, and its answer is returned
    /// for the pipe; null for everything else.</summary>
    public string? Handle(LaunchRequest r)
    {
        if (r.Poke is { } poke)
            return _tabs.FirstOrDefault(t => t.SessionId == poke.SessionId) is { } tab ? tab.PokeMark(poke.Text) : "no-tab";
        if (r.Close is { } close)
        {
            // every tab on that id (a handed-off tab keeps its row), so none of them comes back on a restart
            if (close.Match(_tabs.Select(t => t.SessionId), out var ambiguous) is not { } closeSid) return ambiguous ? "ambiguous" : "no-tab";
            foreach (var t in _tabs.Where(t => string.Equals(t.SessionId, closeSid, StringComparison.OrdinalIgnoreCase)).ToList()) CloseSession(t);
            return "closed";
        }
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        if (r.Error is { } error)
        {
            MessageBox.Show(this, error, "token-chat", MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }
        if (r.ResumeSessionId is { } sid && _tabs.FirstOrDefault(t => t.SessionId == sid) is { } open)
        {
            Select(open);
            return null;
        }
        if (r.Replace is { } old && r.Directory is { } dir
            && _tabs.FirstOrDefault(t => string.Equals(t.SessionId, old, StringComparison.OrdinalIgnoreCase)) is { } prev)
        {
            HandOver(prev, Create(dir, null, false, r.Model, r.Effort, r.Prompt));
            return null;
        }
        if (r.Restore is { } manifest)
        {
            Restore(manifest);
            return null;
        }
        if (r.Preview is { } fixtures)
            foreach (var fixture in fixtures)
                Show(new SessionTab(new LaunchOptions { WorkingDirectory = Path.GetDirectoryName(fixture)! },
                    replay: new ReplayTransport(File.ReadLines(fixture).Where(l => l.Length > 0).ToList(), holdOpen: true)));
        else if (r.Directory is { } directory) Open(directory, r.ResumeSessionId, r.Lite, r.Model, r.Effort, r.Prompt);
        return null;
    }

    public void Open(string directory) => Open(directory, null, false, null, null, null);

    /// <summary>The widget's Parked enter, in this window: a new tab in the checkpoint's folder, on the model and effort
    /// it was parked on, whose first message is the /unpark. A window still holding the strand is brought forward
    /// instead: unparking beside it would make two windows on one strand.</summary>
    async void Unpark(Checkpoint c)
    {
        var here = c.Sid.Length > 0
            ? _tabs.FirstOrDefault(t => string.Equals(t.SessionId, c.Sid, StringComparison.OrdinalIgnoreCase)) : null;
        if (here is not null) { Select(here); Side.Say($"{c.Topic} is still open here"); return; }
        if (c.Alive && SessionTab.Feed.Value.Session(c.Sid) is { } s)
        {
            Side.Say($"{c.Topic} is still open elsewhere - bringing it forward");
            Side.Say(await SessionControl.OpenAsync(c.Sid, c.Cwd, (int)SidebarItem.Num(s, "pid")));
            return;
        }
        if (!Directory.Exists(c.Cwd)) { Side.Say($"{c.Topic}: the folder is gone"); return; }
        Open(c.Cwd, null, false, c.Model.Length > 0 ? c.Model : null, c.Effort.Length > 0 ? c.Effort : null, c.UnparkPrompt);
        Side.Say(c.BehindMin > 0 ? $"unparking {c.Topic} - its window worked {c.BehindMin}m past the checkpoint"
            : $"unparking {c.Topic}");
    }

    void Open(string directory, string? resume, bool lite, string? model, string? effort, string? prompt) =>
        Show(Create(directory, resume, lite, model, effort, prompt));

    SessionTab Create(string directory, string? resume, bool lite, string? model, string? effort, string? prompt, string? mode = null)
    {
        var tab = new SessionTab(new LaunchOptions
        {
            WorkingDirectory = directory,
            Profile = lite || Side.LiteBox.IsChecked == true ? Profile.Lite : Profile.Full,
            // a new session starts on the sidebar's defaults; a resumed one keeps what it ran on
            Model = model ?? Model ?? (resume is null ? _sidebar.Defaults.Model : null),
            Effort = effort ?? (resume is null ? _sidebar.Defaults.Effort : null),
            ResumeSessionId = resume,
            PermissionMode = mode ?? "auto",
        }, prompt);
        if (resume is not null) _ = AddHistory(tab, resume, directory, "earlier");
        return tab;
    }

    /// <summary>A resumed or read-only session gets its own turns back, read from its transcript, under the folds of
    /// the sessions it took over by /handoff. A read-only tab's own fold starts open: it is the whole tab.</summary>
    static Task AddHistory(SessionTab tab, string sid, string directory, string kind)
    {
        var olds = HandoffChain.Olds(HandoffChain.DefaultPath, sid);
        var own = Task.CompletedTask;
        for (var i = 0; i <= olds.Count; i++)
        {
            var segment = i < olds.Count ? new SegmentItem(olds[i], [], "handed off")
                : new SegmentItem(sid, [], kind) { IsExpanded = tab.IsViewOnly };
            tab.Items.Insert(i, segment);
            var fill = FillHistory(segment, directory);
            if (i == olds.Count) own = fill;
        }
        return own;
    }

    /// <summary>A fold's turns from its session's transcript, read off the UI thread. Only the bytes there now: a
    /// resumed session appends its new turns to the same file, and this tab draws those live.</summary>
    static async Task FillHistory(SegmentItem segment, string cwd)
    {
        segment.State = "reading";
        var path = TokenChat.Core.Analytics.TranscriptIndex.Find(RecentProjects.DefaultRoot, segment.SessionId);
        var items = path is null ? null : await Task.Run(() =>
        {
            try
            {
                var upTo = new FileInfo(path).Length;
                return TranscriptReader.Read(TranscriptReader.Lines(path, upTo), cwd).Items.ToList();
            }
            catch (IOException) { return null; }
        });
        if (items is null)
        {
            segment.Items.Add(new NoteItem(NoteKind.Info, "No transcript to show", path ?? "no transcript for this session"));
            segment.State = "ended";
            return;
        }
        foreach (var item in items) segment.Items.Add(item);
        var prompts = items.OfType<UserItem>().Count();
        segment.State = $"{prompts} prompt{(prompts == 1 ? "" : "s")}";
    }

    /// <summary>A /handoff's new session takes the old one's tab: the old transcript folds above it, earlier hand-offs
    /// stay folds of their own. The old session finishes its /handoff turn out of sight (its --block and reply), then
    /// goes; one that has not ended its turn in 2 minutes is closed anyway.</summary>
    void HandOver(SessionTab prev, SessionTab tab)
    {
        _manager.HandedOver(prev, tab);
        while (prev.Items.Count > 0 && prev.Items[0] is SegmentItem earlier)
        {
            prev.Items.RemoveAt(0);
            tab.Items.Add(earlier);
        }
        var segment = new SegmentItem(prev.SessionId ?? "unknown", prev.Items);
        tab.Items.Add(segment);
        prev.HandedOff = true;
        _tabs[_tabs.IndexOf(prev)] = tab;
        Select(tab);
        _ = tab.StartAsync();
        Retire(prev, segment);
        // recorded once the new session has an id, which init brings before its first turn ends
        var olds = tab.Items.OfType<SegmentItem>().Select(s => s.SessionId).Where(s => s != "unknown").Distinct().ToList();
        void Record()
        {
            tab.TurnEnded -= Record;
            if (tab.SessionId is { } sid) HandoffChain.Record(HandoffChain.DefaultPath, sid, olds);
        }
        tab.TurnEnded += Record;
    }

    async void Retire(SessionTab prev, SegmentItem segment)
    {
        var ended = new TaskCompletionSource();
        prev.TurnEnded += () => ended.TrySetResult();
        var done = prev.State != "working"
            || await Task.WhenAny(ended.Task, Task.Delay(TimeSpan.FromMinutes(2))) == ended.Task;
        prev.StopRendering();
        await prev.DisposeAsync();
        segment.State = done ? "ended" : "cut short after 2 min";
    }

    /// <summary>After the last session of its project, else at the end.</summary>
    void Show(SessionTab tab)
    {
        var last = -1;
        for (var i = 0; i < _tabs.Count; i++) if (_tabs[i].ProjectKey == tab.ProjectKey) last = i;
        _tabs.Insert(last < 0 ? _tabs.Count : last + 1, tab);
        Select(tab);
        _ = tab.StartAsync();
    }

    void OnUpdatePill(object sender, RoutedEventArgs e) => _updater.Offer();

    /// <summary>Every tab as it is now, in the sidebar's order, for the relaunch to reopen; the composer's text included.</summary>
    RestoreManifest Snapshot(string reason)
    {
        SessionView.SaveAllDrafts();
        // an exited tab (its claude ended or was killed, e.g. by the manager's close_session.py) is not brought back
        var tabs = _tabs.Where(t => !t.HandedOff && !t.IsReplay && !t.IsViewOnly && !t.Exited).ToList();
        return new RestoreManifest(DateTimeOffset.Now,
            tabs.Select(t => new RestoreTab(t.Options.WorkingDirectory, t.SessionId, t.Options.Profile == Profile.Lite,
                t.CurrentModel, t.CurrentEffort, t.CurrentMode, string.IsNullOrWhiteSpace(t.Draft) ? null : t.Draft,
                t.Topic, t.MasterSid, t.Locked)).ToList(),
            Current is { } c ? Math.Max(0, tabs.IndexOf(c)) : 0, WindowState == WindowState.Maximized, reason);
    }

    /// <summary>A <see cref="RestoreManifest"/>'s tabs, in order: each resumed where it has a transcript, else a fresh
    /// session in its folder, on the model, effort and mode it ran on, with its draft and master link. The manifest is
    /// set aside once read, so a later launch does not reopen them twice.</summary>
    void Restore(string path)
    {
        var m = RestoreManifest.Load(path);
        RestoreManifest.MarkDone(path);
        if (m is null) { MessageBox.Show(this, $"Could not read {path}; no sessions were reopened.", "token-chat"); return; }
        if (m.Maximized) WindowState = WindowState.Maximized;
        var opened = new List<SessionTab>();
        var notes = new List<string>();
        foreach (var t in m.Tabs)
        {
            if (t.Sid is { } open && _tabs.FirstOrDefault(x => string.Equals(x.SessionId, open, StringComparison.OrdinalIgnoreCase)) is { } here)
            {
                opened.Add(here);
                continue;
            }
            if (!Directory.Exists(t.Cwd)) { notes.Add($"{t.Cwd}: the folder is gone, not reopened"); continue; }
            var resume = t.Sid is { } sid && RestoreManifest.TranscriptExists(sid) ? sid : null;
            if (resume is null && t.Sid is not null) notes.Add($"{Path.GetFileName(t.Cwd)}: had no first prompt yet, opened fresh");
            var tab = Create(t.Cwd, resume, t.Lite, t.Model, t.Effort, null, t.Mode);
            tab.Draft = t.Draft ?? "";
            tab.DraftCaret = tab.Draft.Length;
            if (resume is not null) tab.RestoreDelegate(t.Topic, t.MasterSid, t.Locked);
            _tabs.Add(tab);
            opened.Add(tab);
            _ = tab.StartAsync();
        }
        if (opened.Count > 0) Select(opened[Math.Clamp(m.Current, 0, opened.Count - 1)]);
        var said = $"{opened.Count} session{(opened.Count == 1 ? "" : "s")} reopened after the {m.Reason}";
        var result = Updater.TakeResult();
        Side.Say(result is { Ok: true } ok ? $"{ok.Text.Split('\n')[0]} · {said}" : said);
        if (result is { Ok: false } bad) notes.Insert(0, bad.Text);
        if (notes.Count > 0)
            MessageBox.Show(this, string.Join("\n\n", notes), $"TokenChat {m.Reason}", MessageBoxButton.OK,
                result is { Ok: false } ? MessageBoxImage.Warning : MessageBoxImage.Information);
    }

    void ShowStart() => Start.Show(RecentProjects.Load(RecentProjects.DefaultRoot), canCancel: _tabs.Count > 0);

    /// <summary>The row's close: the session's process goes; the chat moves to the session that took its place.</summary>
    async void CloseSession(SessionTab tab)
    {
        var at = _tabs.IndexOf(tab);
        if (at < 0) return;
        _manager.Closing(tab);
        _tabs.Remove(tab);
        if (Current == tab)
        {
            if (_tabs.Count > 0) Select(_tabs[Math.Min(at, _tabs.Count - 1)]);
            else
            {
                Chat.Content = null;
                ShowStart();
            }
        }
        tab.StopRendering();
        await tab.DisposeAsync();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        foreach (var tab in _tabs) tab.StopRendering();
        // Off the UI thread, so nothing in the session's shutdown waits on the dispatcher this call blocks.
        var all = _tabs.ToList();
        Task.Run(() => Task.WhenAll(all.Select(t => t.DisposeAsync().AsTask()))).Wait(TimeSpan.FromSeconds(5));
        base.OnClosing(e);
    }
}
