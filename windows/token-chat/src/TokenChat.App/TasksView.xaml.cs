using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using TokenChat.Core;

namespace TokenChat.App;

/// <summary>The board's task table on the Manager page (it replaced the organogram, whose tabs moved into the sidebar's
/// rows): one grid, a header row then a row per task. Redrawn while visible on the sidebar's (debounced) refresh; the
/// board itself is read at most every 30 s (BoardQueue.Board).</summary>
public partial class TasksView : UserControl
{
    bool _queued;
    readonly HashSet<string> _open = new(StringComparer.Ordinal);

    /// <summary>The status filter's states, label and colour, in board order.</summary>
    static readonly (string State, string Label, string Brush)[] States =
    [
        ("in_progress", "in progress", "Blue"), ("plan_review", "plan review", "Yellow"), ("ready", "ready", "Green"),
        ("blocked", "blocked", "Orange"), ("completed", "done", "Faint"),
    ];

    /// <summary>States shown: open work by default; kept for the app's run (static, so the choice survives the pop-up closing).</summary>
    static readonly HashSet<string> Shown = new(StringComparer.Ordinal) { "in_progress", "plan_review", "ready" };

    static void Paint(CheckBox box, bool on, string brush)
    {
        box.SetResourceReference(ForegroundProperty, on ? brush : "Faint");
        box.Opacity = on ? 1 : .55;
    }

    public TasksView()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => { if (IsVisible) Schedule(); };
        foreach (var (state, label, brush) in States)
        {
            var box = new CheckBox { Content = label, IsChecked = Shown.Contains(state), ToolTip = "show " + label + " tasks" };
            box.SetResourceReference(StyleProperty, "TextToggle");
            box.Checked += (_, _) => { Shown.Add(state); Paint(box, true, brush); Schedule(); };
            box.Unchecked += (_, _) => { Shown.Remove(state); Paint(box, false, brush); Schedule(); };
            Paint(box, box.IsChecked == true, brush);
            Filter.Children.Add(box);
        }
    }

    public void Bind(Sidebar side)
    {
        side.Refreshed += Schedule;
        // board/tasks writes (a claim, a plan, a note) redraw an open table without waiting for the 30 s cache
        BoardQueue.Changed += () => Dispatcher.BeginInvoke(Schedule);
        BoardQueue.Watch();
    }

    void Schedule()
    {
        if (!IsVisible || _queued) return;
        _queued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { _queued = false; Draw(); });
    }

    static readonly string[] Heads = ["", "project", "task", "status", "owner", "updated", "blocked by", "needs you"];

    void Draw()
    {
        var all = BoardQueue.Board();
        var now = DateTime.Now;
        var done = all.Count(t => t.State == "completed");
        var tasks = all.Where(t => Shown.Contains(t.State)).ToList();
        TaskTable.Children.Clear();
        TaskTable.RowDefinitions.Clear();
        if (TaskTable.ColumnDefinitions.Count == 0)
            for (var c = 0; c < Heads.Length; c++)
                TaskTable.ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = c == 2 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto,
                    MaxWidth = c is 1 or 4 ? 180 : double.PositiveInfinity,
                });
        var yours = all.Count(t => t.NeedsUser.Length > 0);
        TaskCount.Text = all.Count == 0 ? "" : $"{all.Count - done} open · {done} done today" + (yours > 0 ? $" · {yours} need you" : "");
        TaskTable.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var c = 0; c < Heads.Length; c++) Cell(0, c, Heads[c], "Faint", semi: true);
        if (tasks.Count == 0)
        {
            TaskTable.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetColumnSpan(Cell(1, 1, all.Count == 0 ? "No board tasks open or finished today" : "No tasks in the shown states", "Faint"), Heads.Length - 1);
            return;
        }
        _open.IntersectWith(all.Select(t => t.Id));
        var r = 0;
        foreach (var t in tasks)
        {
            r++;
            var fin = t.State == "completed";
            var has = t.Brief.Length + t.Plan.Length + t.Summary.Length > 0;
            var open = has && _open.Contains(t.Id);
            TaskTable.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            if (has)
            {
                var caret = Cell(r, 0, open ? "▾" : "▸", "Dim");
                caret.ToolTip = open ? "hide brief, plan and summary" : "brief, plan and summary";
                Toggle(caret, t.Id);
            }
            Cell(r, 1, t.Project, fin ? "Faint" : "Dim");
            var title = Cell(r, 2, t.Title, fin ? "Faint" : "Text");
            title.ToolTip = t.Id + " · " + t.Title;
            if (has) Toggle(title, t.Id);
            Cell(r, 3, t.State switch { "plan_review" => "plan review", "in_progress" => "in progress", "completed" => "done", var s => s },
                t.State switch { "plan_review" => "Yellow", "in_progress" => "Blue", "ready" => "Green", "blocked" => "Orange", _ => "Faint" });
            Cell(r, 4, t.Owner, fin ? "Faint" : "Dim");
            Cell(r, 5, BoardQueue.Age(t.Updated, now), "Faint").ToolTip = t.Updated;
            Cell(r, 6, string.Join(", ", t.BlockedBy), "Orange");
            Cell(r, 7, t.NeedsUser, "Yellow", semi: true);
            if (!open) continue;
            r++;
            TaskTable.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var box = new StackPanel { Margin = new Thickness(0, 2, 0, 8) };
            foreach (var (head, text) in new[] { ("brief", t.Brief), ("plan", t.Plan), ("summary", t.Summary) })
            {
                if (text.Length == 0) continue;
                var h = new TextBlock { Text = head, FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 1) };
                h.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
                box.Children.Add(h);
                // read-only and selectable (copyable); about 14 lines, then its own scroll
                var body = new TextBox
                {
                    Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontSize = 12, MaxHeight = 14 * 16.5,
                    BorderThickness = new Thickness(0), Background = Brushes.Transparent, Padding = new Thickness(0),
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                };
                body.SetResourceReference(TextBox.ForegroundProperty, "Text");
                body.SetResourceReference(TextBox.CaretBrushProperty, "Text");
                box.Children.Add(body);
            }
            Grid.SetRow(box, r);
            Grid.SetColumn(box, 1);
            Grid.SetColumnSpan(box, Heads.Length - 1);
            TaskTable.Children.Add(box);
        }
    }

    void Toggle(TextBlock tb, string id)
    {
        tb.Cursor = System.Windows.Input.Cursors.Hand;
        tb.MouseLeftButtonUp += (_, e) =>
        {
            if (!_open.Remove(id)) _open.Add(id);
            e.Handled = true;
            Draw();
        };
    }

    TextBlock Cell(int row, int col, string text, string brush, bool semi = false)
    {
        var tb = new TextBlock
        {
            Text = text, FontSize = row == 0 ? 11 : 12, Margin = new Thickness(0, row == 0 ? 0 : 3, col == 0 ? 8 : 16, row == 0 ? 3 : 0),
            TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = semi ? FontWeights.SemiBold : FontWeights.Normal,
        };
        System.Windows.Documents.Typography.SetNumeralAlignment(tb, FontNumeralAlignment.Tabular);
        tb.SetResourceReference(TextBlock.ForegroundProperty, brush);
        Grid.SetRow(tb, row);
        Grid.SetColumn(tb, col);
        TaskTable.Children.Add(tb);
        return tb;
    }
}
