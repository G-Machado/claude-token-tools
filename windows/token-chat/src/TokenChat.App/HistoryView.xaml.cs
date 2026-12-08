using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using TokenChat.Core;
using TokenChat.Core.Analytics;
using TokenChat.Core.Transcript;

namespace TokenChat.App;

/// <summary>The sidebar's history row: past sessions per project with title, date, cycles and tokens. Double-click or
/// Enter opens one read-only (<see cref="SessionTab.IsViewOnly"/>). With "in text" the box searches what was said
/// (<see cref="TranscriptSearch"/>) and a hit opens its session scrolled to the turn.</summary>
public partial class HistoryView : UserControl
{
    public sealed record Row(PastSession Session, SearchHit? Hit = null)
    {
        public string Heading => Hit is { } h
            ? $"{Session.Heading} · turn {h.Turn + 1} · {(h.Assistant ? "reply" : "prompt")}" : Session.Heading;
        public string Path => Session.Path;
        public string Meta
        {
            get
            {
                if (Hit is { } h) return h.Snippet;
                var s = Session;
                var age = DateTime.UtcNow - s.LastWriteUtc;
                var ago = age.TotalHours < 1 ? $"{Math.Max(0, (int)age.TotalMinutes)}m ago" : age.TotalDays < 1 ? $"{(int)age.TotalHours}h ago"
                    : s.LastWriteUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
                return $"{s.Project} · {ago} · {s.Cycles} cycle{(s.Cycles == 1 ? "" : "s")} · {Tokens.K((long)s.Weighted)} weighted"
                    + (s.CostUsd > 0 ? $" · ${s.CostUsd:F2}" : "") + (s.TokenChat ? " · TokenChat" : " · terminal");
            }
        }
    }

    List<Row> _all = [];
    bool _loading;
    readonly DispatcherTimer _debounce;
    int _searchRun;

    public HistoryView()
    {
        InitializeComponent();
        _debounce = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Normal, (_, _) => { _debounce!.Stop(); Search(); }, Dispatcher);
        _debounce.Stop();
    }

    /// <summary>A row chosen: MainWindow opens it read-only.</summary>
    public event Action<PastSession, SearchHit?>? Open;

    /// <summary>Re-reads the list each time the page shows; the transcripts' parse is cached, titles are a tail read.</summary>
    public async void Refresh()
    {
        if (_loading) return;
        _loading = true;
        Count.Text = "reading transcripts…";
        try
        {
            var root = RecentProjects.DefaultRoot;
            _all = (await Task.Run(() => PastSessions.Load(root))).Select(s => new Row(s)).ToList();
            Apply();
        }
        catch (IOException ex) { Count.Text = ex.Message; }
        finally { _loading = false; }
        Filter.Focus();
    }

    void Apply()
    {
        if (InText.IsChecked == true) { _debounce.Stop(); _debounce.Start(); return; }
        var f = Filter.Text.Trim();
        var shown = _all.Where(r => r.Session.Matches(f)).ToList();
        List.ItemsSource = shown;
        Count.Text = f.Length == 0 ? $"{_all.Count} sessions" : $"{shown.Count} of {_all.Count}";
    }

    /// <summary>The text index is brought up to date (only changed files are re-read) and queried off the UI thread;
    /// a later keystroke's search supersedes this one.</summary>
    async void Search()
    {
        var q = Filter.Text.Trim();
        var run = ++_searchRun;
        if (q.Length < 2) { List.ItemsSource = null; Count.Text = "type 2+ characters"; return; }
        Count.Text = TranscriptSearch.Shared.Count == 0 ? "indexing transcripts…" : "searching…";
        var sessions = _all.Select(r => r.Session).ToDictionary(s => s.Path, StringComparer.OrdinalIgnoreCase);
        var files = sessions.Values.Select(s => new TranscriptFile(s.Path, s.SessionId, s.Cwd, null, s.LastWriteUtc, s.Bytes)).ToList();
        List<SearchHit> hits;
        try { hits = await Task.Run(() => { TranscriptSearch.Shared.Build(files); return TranscriptSearch.Shared.Find(q, Max); }); }
        catch (IOException ex) { Count.Text = ex.Message; return; }
        if (run != _searchRun) return;
        var rows = hits.Where(h => sessions.ContainsKey(h.Path)).Select(h => new Row(sessions[h.Path], h)).ToList();
        List.ItemsSource = rows;
        Count.Text = rows.Count >= Max ? $"first {Max} hits" : $"{rows.Count} hit{(rows.Count == 1 ? "" : "s")}";
    }

    const int Max = 300;

    void OnInText(object sender, RoutedEventArgs e)
    {
        _searchRun++;
        if (InText.IsChecked == true) Search(); else Apply();
        Filter.Focus();
    }

    void OnFilter(object sender, TextChangedEventArgs e) => Apply();

    void OnOpen(object sender, MouseButtonEventArgs e)
    {
        if (List.SelectedItem is Row r) Open?.Invoke(r.Session, r.Hit);
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && List.SelectedItem is Row r) { Open?.Invoke(r.Session, r.Hit); e.Handled = true; }
    }
}
