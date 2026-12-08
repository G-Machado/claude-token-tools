using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TokenChat.Core;
using TokenChat.Core.Analytics;
using TokenChat.Core.Transcript;

namespace TokenChat.App;

/// <summary>The sidebar's history row: past sessions per project with title, date, cycles and tokens. Double-click or
/// Enter opens one read-only (<see cref="SessionTab.IsViewOnly"/>).</summary>
public partial class HistoryView : UserControl
{
    public sealed record Row(PastSession Session)
    {
        public string Heading => Session.Heading;
        public string Path => Session.Path;
        public string Meta
        {
            get
            {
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

    public HistoryView() => InitializeComponent();

    /// <summary>A row chosen: MainWindow opens it read-only.</summary>
    public event Action<PastSession>? Open;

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
        var f = Filter.Text.Trim();
        var shown = _all.Where(r => r.Session.Matches(f)).ToList();
        List.ItemsSource = shown;
        Count.Text = f.Length == 0 ? $"{_all.Count} sessions" : $"{shown.Count} of {_all.Count}";
    }

    void OnFilter(object sender, TextChangedEventArgs e) => Apply();

    void OnOpen(object sender, MouseButtonEventArgs e)
    {
        if (List.SelectedItem is Row r) Open?.Invoke(r.Session);
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && List.SelectedItem is Row r) { Open?.Invoke(r.Session); e.Handled = true; }
    }
}
