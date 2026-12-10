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

    public TasksView()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => { if (IsVisible) Schedule(); };
        DoneBox.Checked += (_, _) => Schedule();
        DoneBox.Unchecked += (_, _) => Schedule();
    }

    public void Bind(Sidebar side) => side.Refreshed += Schedule;

    void Schedule()
    {
        if (!IsVisible || _queued) return;
        _queued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { _queued = false; Draw(); });
    }

    static readonly string[] Heads = ["project", "task", "status", "owner", "updated", "blocked by", "needs you"];

    void Draw()
    {
        var all = BoardQueue.Board();
        var now = DateTime.Now;
        var done = all.Count(t => t.State == "completed");
        var tasks = DoneBox.IsChecked == true ? all : all.Where(t => t.State != "completed").ToList();
        TaskTable.Children.Clear();
        TaskTable.RowDefinitions.Clear();
        if (TaskTable.ColumnDefinitions.Count == 0)
            for (var c = 0; c < Heads.Length; c++)
                TaskTable.ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = c == 1 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto,
                    MaxWidth = c is 0 or 3 ? 180 : double.PositiveInfinity,
                });
        var yours = all.Count(t => t.NeedsUser.Length > 0);
        TaskCount.Text = all.Count == 0 ? "" : $"{all.Count - done} open · {done} done today" + (yours > 0 ? $" · {yours} need you" : "");
        TaskTable.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var c = 0; c < Heads.Length; c++) Cell(0, c, Heads[c], "Faint", semi: true);
        if (tasks.Count == 0)
        {
            TaskTable.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetColumnSpan(Cell(1, 0, all.Count == 0 ? "No board tasks open or finished today" : "No open board tasks", "Faint"), Heads.Length);
            return;
        }
        for (var i = 0; i < tasks.Count; i++)
        {
            var t = tasks[i];
            var r = i + 1;
            var fin = t.State == "completed";
            TaskTable.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Cell(r, 0, t.Project, fin ? "Faint" : "Dim");
            Cell(r, 1, t.Title, fin ? "Faint" : "Text").ToolTip = t.Id + " · " + t.Title;
            Cell(r, 2, t.State switch { "plan_review" => "plan review", "in_progress" => "in progress", "completed" => "done", var s => s },
                t.State switch { "plan_review" => "Yellow", "in_progress" => "Blue", "ready" => "Green", "blocked" => "Orange", _ => "Faint" });
            Cell(r, 3, t.Owner, fin ? "Faint" : "Dim");
            Cell(r, 4, BoardQueue.Age(t.Updated, now), "Faint").ToolTip = t.Updated;
            Cell(r, 5, string.Join(", ", t.BlockedBy), "Orange");
            Cell(r, 6, t.NeedsUser, "Yellow", semi: true);
        }
    }

    TextBlock Cell(int row, int col, string text, string brush, bool semi = false)
    {
        var tb = new TextBlock
        {
            Text = text, FontSize = row == 0 ? 11 : 12, Margin = new Thickness(0, row == 0 ? 0 : 3, 16, row == 0 ? 3 : 0),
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
