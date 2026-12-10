using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using TokenChat.Core;

namespace TokenChat.App;

/// <summary>Draws the Core organogram: cards and elbow connectors from OrgLayout, theme brushes only. Rebuilt while
/// visible, on the sidebar's (debounced) refresh and when the parked list changes.</summary>
public partial class OrgView : UserControl
{
    Sidebar? _side;
    IReadOnlyDictionary<string, SessionTab> _tabs = new Dictionary<string, SessionTab>();
    bool _queued;
    int _per;
    /// <summary>Cards whose read comments are shown as rows.</summary>
    readonly HashSet<string> _expanded = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Session cards whose queued board tasks are shown as rows under them.</summary>
    readonly HashSet<string> _peek = new(StringComparer.OrdinalIgnoreCase);

    static double Avail(double width) => width - SystemParameters.VerticalScrollBarWidth;

    /// <summary>A session card (its tab), the manager card (its tab, when open).</summary>
    public event Action<SessionTab>? SelectTab;
    public event Action<Checkpoint>? Unpark;
    /// <summary>"+n parked": the sidebar's parked pane has the full list.</summary>
    public event Action? ShowParked;
    /// <summary>A card the docked manager can be asked about was clicked: focus its chat on it (OrgFocus).</summary>
    public event Action<OrgNode>? Talk;
    /// <summary>True while a manager is docked; else a click goes to the card's tab as before.</summary>
    public Func<bool>? CanTalk { get; set; }

    public OrgView()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => { if (IsVisible) Schedule(); };
        // the columns wrap to the width: a new width that changes the band size redraws
        Scroll.SizeChanged += (_, e) => { if (e.WidthChanged && OrgLayout.PerBand(Avail(e.NewSize.Width)) != _per) Schedule(); };
        Legend.Children.Add(Key("Yellow", "waiting on you"));
        Legend.Children.Add(Key("Blue", "master"));
        Legend.Children.Add(Key("Green", "manager"));
    }

    public void Bind(Sidebar side)
    {
        _side = side;
        side.Refreshed += Schedule;
        side.Parked.CollectionChanged += (object? _, NotifyCollectionChangedEventArgs _) => Schedule();
    }

    void Schedule()
    {
        if (!IsVisible || _queued) return;
        _queued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { _queued = false; Draw(); });
    }

    void Draw()
    {
        if (_side is null) return;
        // beside the docked manager: live tabs only, no manager card (its chat is right there), no legend or totals
        var minimal = Minimal;
        var (tree, tabs) = _side.Org(_expanded, liveOnly: minimal, queued: _peek);
        if (minimal) tree = tree with { Manager = null };
        _tabs = tabs;
        Totals.Text = minimal ? "" : tree.Header;
        Legend.Visibility = minimal ? Visibility.Collapsed : Visibility.Visible;
        var avail = Avail(Scroll.ActualWidth > 0 ? Scroll.ActualWidth : ActualWidth);
        _per = OrgLayout.PerBand(avail);
        var place = OrgLayout.Place(tree, avail > 0 ? avail : double.PositiveInfinity);
        Board.Children.Clear();
        Board.Width = place.Width;
        Board.Height = place.Height;
        if (place.Boxes.Count == 0)
        {
            var empty = new TextBlock { Text = "No open sessions · open one from a tab and it shows up here", FontSize = 13 };
            empty.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
            Canvas.SetLeft(empty, 24);
            Canvas.SetTop(empty, 24);
            Board.Children.Add(empty);
            Board.Width = Math.Max(Board.Width, 480);
            Board.Height = Math.Max(Board.Height, 80);
            return;
        }
        // lines first, so the cards sit on them
        foreach (var l in place.Lines) Board.Children.Add(Line(l));
        foreach (var (text, x, y) in place.Labels)
        {
            var label = new TextBlock { Text = text, FontSize = 11.5, FontWeight = FontWeights.SemiBold };
            label.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
            Canvas.SetLeft(label, x + 2);
            Canvas.SetTop(label, y);
            Board.Children.Add(label);
        }
        foreach (var (node, rect) in place.Boxes)
        {
            var card = Card(node);
            card.Width = rect.W;
            card.Height = rect.H;
            Canvas.SetLeft(card, rect.X);
            Canvas.SetTop(card, rect.Y);
            Board.Children.Add(card);
        }
    }

    static Path Line(OrgLine l)
    {
        var fig = new PathFigure { StartPoint = new Point(l.Points[0].X + .5, l.Points[0].Y) };
        foreach (var (x, y) in l.Points.Skip(1)) fig.Segments.Add(new LineSegment(new Point(x + .5, y + .5), true));
        var path = new Path { Data = new PathGeometry([fig]), StrokeThickness = 1, SnapsToDevicePixels = true };
        path.SetResourceReference(Shape.StrokeProperty, l.To.WaitsBelow ? "Yellow" : "Line");
        if (l.To.Kind is OrgKind.Parked or OrgKind.More) path.StrokeDashArray = [2, 3];
        return path;
    }

    /// <summary>True while a manager is docked beside the page: the plain, live-only organogram.</summary>
    bool Minimal => CanTalk?.Invoke() == true;

    FrameworkElement Card(OrgNode n)
    {
        if (n.Kind == OrgKind.Task) return TaskRow(n);
        var minimal = Minimal;
        var flat = n.Kind is OrgKind.Parked or OrgKind.More;
        var chip = n.Kind == OrgKind.Project && n.Dim;
        var title = new TextBlock
        {
            Text = n.Kind == OrgKind.Parked ? "◦ " + n.Title : n.Title, FontSize = flat ? 12 : n.Kind == OrgKind.Manager ? 14.5 : 13,
            FontWeight = n.Kind is OrgKind.Manager or OrgKind.Project ? FontWeights.SemiBold : FontWeights.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
            ToolTip = n.Title, // the whole title when the card trims it
        };
        title.SetResourceReference(TextBlock.ForegroundProperty, flat ? "Dim" : "Text");
        var head = new DockPanel { LastChildFill = true };
        if (n.Kind == OrgKind.Comment && n.Comment!.Read)
            head.Children.Add(Glyph("\uE73E", "Green", 10, new Thickness(0, 1, 6, 0)));
        else if (n.Kind == OrgKind.Comment)
            head.Children.Add(Glyph("\uE8BD", "Dim", 10, new Thickness(0, 1, 6, 0)));
        else if (n.Kind == OrgKind.Project && !n.Dim)
            head.Children.Add(Glyph("\uE8B7", "Dim", 11, new Thickness(0, 1, 6, 0)));
        if (n.Kind == OrgKind.Manager) head.Children.Add(Glyph("\uE77B", "Dim", 11, new Thickness(0, 1, 5, 0)));
        if (n.Kind != OrgKind.Comment && (!flat && n.Kind != OrgKind.Project || n.Status == OrgStatus.Waiting))
            head.Children.Add(StatusDot(n.Status));
        // right-docked, so before the title: the open button, then the read-comments toggle
        var go = Target(n);
        var talk = CanTalk?.Invoke() == true && OrgFocus.Line(n) is not null;
        // a session card's click shows its queued tasks; a card that talks to the manager on a click: its tab (or
        // unpark) moves to the open button and a double-click
        var peek = n.Kind == OrgKind.Session;
        FrameworkElement? open = (talk || peek) && go is not null ? OpenButton(n, go) : null;
        if (open is not null) { DockPanel.SetDock(open, Dock.Right); head.Children.Add(open); }
        if (n.ReadComments.Count > 0) { var read = ReadToggle(n); DockPanel.SetDock(read, Dock.Right); head.Children.Add(read); }
        if (flat && n.Sub.Length > 0)
        {
            var age = new TextBlock { Text = n.Sub, FontSize = 11, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            System.Windows.Documents.Typography.SetNumeralAlignment(age, FontNumeralAlignment.Tabular);
            age.SetResourceReference(TextBlock.ForegroundProperty, n.Parked?.Stale == true ? "Orange" : "Faint");
            DockPanel.SetDock(age, Dock.Right);
            head.Children.Add(age);
        }
        head.Children.Add(title);

        var body = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        body.Children.Add(head);
        var subText = minimal ? OrgModel.Brief(n) : n.Sub;
        if (!flat && subText.Length > 0)
        {
            var sub = new TextBlock { Text = subText, FontSize = 11.5, Margin = new Thickness(0, chip ? 1 : 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            sub.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
            System.Windows.Documents.Typography.SetNumeralAlignment(sub, FontNumeralAlignment.Tabular);
            body.Children.Add(sub);
        }

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        if (!flat && (!minimal || n.Accent == OrgAccent.Yellow))
        {
            var edge = new Border { Width = 3, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 1, 10, 1) };
            edge.SetResourceReference(Border.BackgroundProperty, n.Accent switch
            {
                OrgAccent.Yellow => "Yellow", OrgAccent.Blue => "Blue", OrgAccent.Green => "Green", _ => "Line",
            });
            grid.Children.Add(edge);
        }
        Grid.SetColumn(body, 1);
        grid.Children.Add(body);

        // the accent washes the card's ground (a translucent tint over the opaque ground, so lines never show through)
        var radius = new CornerRadius(flat ? 4 : 8);
        var wash = new Border { Child = grid, CornerRadius = radius, Background = Brushes.Transparent };
        if (!flat && !chip && n.Accent != OrgAccent.None)
            wash.SetResourceReference(Border.BackgroundProperty, n.Accent switch
            {
                OrgAccent.Yellow => "YellowTint", OrgAccent.Blue => "BlueTint", _ => "GreenTint",
            });
        var card = new Border
        {
            Child = wash, CornerRadius = radius,
            // minimal: no outline unless the card needs the user
            BorderThickness = new Thickness(flat || minimal && n.Accent != OrgAccent.Yellow ? 0 : 1),
            Padding = new Thickness(0),
            Opacity = chip ? .8 : 1,
            ToolTip = Tip(n),
        };
        wash.Padding = flat ? new Thickness(8, 0, 8, 0) : chip ? new Thickness(10, 4, 12, 4) : new Thickness(10, 7, 12, 7);
        var ground = flat ? "Inset" : n.Kind is OrgKind.Session or OrgKind.Comment ? "Card" : "Track";
        card.SetResourceReference(Border.BackgroundProperty, ground);
        card.SetResourceReference(Border.BorderBrushProperty, n.Accent == OrgAccent.Yellow ? "Yellow" : "Line");
        if (open is not null)
        {
            card.MouseEnter += (_, _) => open.Opacity = 1;
            card.MouseLeave += (_, _) => open.Opacity = OpenRest;
        }
        if (talk || peek || go is not null)
        {
            card.Cursor = Cursors.Hand;
            card.MouseEnter += (_, _) => card.SetResourceReference(Border.BackgroundProperty, "Ghost");
            card.MouseLeave += (_, _) => card.SetResourceReference(Border.BackgroundProperty, ground);
            if (peek)
            {
                var shown = _peek.Contains(n.Key);
                card.ToolTip = (shown ? "hide" : "show") + " its queued tasks" + (talk ? " · ask the manager about it" : "")
                    + (go is null ? "" : " · double-click: go to its tab");
                card.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2 && go is not null) { e.Handled = true; go(); } };
                card.MouseLeftButtonUp += (_, e) =>
                {
                    e.Handled = true;
                    if (!_peek.Remove(n.Key)) _peek.Add(n.Key);
                    if (talk) Talk?.Invoke(n);
                    Draw();
                };
            }
            else if (talk)
            {
                card.ToolTip = "ask the manager about this" + (go is null ? "" : " · double-click: " + (Tip(n) ?? "open"));
                card.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2 && go is not null) { e.Handled = true; go(); } };
                card.MouseLeftButtonUp += (_, e) => { e.Handled = true; Talk?.Invoke(n); };
            }
            else card.MouseLeftButtonUp += (_, e) => { e.Handled = true; go!(); };
        }
        return card;
    }

    /// <summary>The open button's opacity while the pointer is off its card: always there, so it never jumps in.</summary>
    const double OpenRest = .55;

    /// <summary>The open button: what a click did before the card got its own click (its tab, or unpark). A fixed 22 px
    /// square beside the title, faint until its card is hovered; its own hover and press fill it.</summary>
    static FrameworkElement OpenButton(OrgNode n, Action go)
    {
        var glyph = Glyph("\uE8A7", "Dim", 11, new Thickness(0));
        glyph.HorizontalAlignment = HorizontalAlignment.Center;
        var b = new Border
        {
            Child = glyph, Width = 22, Height = 22, CornerRadius = new CornerRadius(4), Margin = new Thickness(6, -3, -4, -3),
            Background = Brushes.Transparent, Cursor = Cursors.Hand, Opacity = OpenRest, VerticalAlignment = VerticalAlignment.Center,
            ToolTip = n.Kind == OrgKind.Parked ? "unpark in a new tab" : n.Kind == OrgKind.Session ? "go to its tab" : Tip(n) ?? "open",
        };
        void Look(string? fill, string fg)
        {
            if (fill is null) b.Background = Brushes.Transparent; else b.SetResourceReference(Border.BackgroundProperty, fill);
            glyph.SetResourceReference(TextBlock.ForegroundProperty, fg);
        }
        b.MouseEnter += (_, _) => Look("Track", "Text");
        b.MouseLeave += (_, _) => Look(null, "Dim");
        b.MouseLeftButtonDown += (_, e) => { e.Handled = true; Look("Line", "Text"); };
        b.MouseLeftButtonUp += (_, e) => { e.Handled = true; Look("Track", "Text"); go(); };
        return b;
    }

    /// <summary>A queued board task under its session card: status dot and plain title; the "n more" / "nothing queued"
    /// row is faint text only.</summary>
    static FrameworkElement TaskRow(OrgNode n)
    {
        var row = new DockPanel { LastChildFill = true, Background = Brushes.Transparent };
        if (n.Task is { } t)
        {
            var dot = new Ellipse { Width = 6, Height = 6, Margin = new Thickness(0, 1, 7, 0), VerticalAlignment = VerticalAlignment.Center };
            dot.SetResourceReference(Shape.FillProperty, t.State switch { "plan_review" => "Orange", "ready" => "Green", _ => "Faint" });
            row.Children.Add(dot);
            row.ToolTip = $"{t.State.Replace('_', ' ')} · {t.Title}";
        }
        var title = new TextBlock { Text = n.Title, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        title.SetResourceReference(TextBlock.ForegroundProperty, n.Task is null ? "Faint" : "Dim");
        row.Children.Add(title);
        return new Border { Child = row, Padding = new Thickness(2, 0, 6, 0) };
    }

    /// <summary>Check + count: the comments the manager has read; a click shows or hides them as rows.</summary>
    FrameworkElement ReadToggle(OrgNode n)
    {
        var open = _expanded.Contains(n.Key);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 0), Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent, Opacity = open ? 1 : .75,
            ToolTip = $"{n.ReadComments.Count} read by the manager · {(open ? "hide" : "show")}" };
        row.Children.Add(Glyph("\uE73E", "Green", 10, new Thickness(0, 1, 3, 0)));
        var count = new TextBlock { Text = n.ReadComments.Count.ToString(), FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
        count.SetResourceReference(TextBlock.ForegroundProperty, "Green");
        row.Children.Add(count);
        row.MouseLeftButtonDown += (_, e) => e.Handled = true;
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (!_expanded.Remove(n.Key)) _expanded.Add(n.Key);
            Draw();
        };
        return row;
    }

    static TextBlock Glyph(string code, string brush, double size, Thickness margin)
    {
        var g = new TextBlock { Text = code, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = size, Margin = margin,
            VerticalAlignment = VerticalAlignment.Center };
        g.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return g;
    }

    Action? Target(OrgNode n)
    {
        if (n.Session is { } s && _tabs.TryGetValue(s.Sid, out var tab)) return () => SelectTab?.Invoke(tab);
        if (n.Parked is { } p && _side?.Parked.FirstOrDefault(c => c.Topic == p.Topic && c.Project == p.Project && c.Cwd == p.Cwd) is { } ck)
            return () => Unpark?.Invoke(ck);
        if (n.Kind == OrgKind.More || n.Kind == OrgKind.Project && n.Dim) return () => ShowParked?.Invoke();
        return null;
    }

    static string? Tip(OrgNode n) => n.Kind switch
    {
        OrgKind.Parked => $"unpark {n.Title} in a new tab",
        OrgKind.More => "the full parked list",
        OrgKind.Project when n.Dim => "nothing open here: the parked list has its strands",
        OrgKind.Project => n.Cwd.Length > 0 ? n.Cwd : null,
        OrgKind.Comment => n.Comment!.Text,
        _ => n.Session is { } s ? $"{s.Status.ToString().ToLowerInvariant()} · {s.Cwd}" : null,
    };

    static string DotOf(OrgStatus s) => s switch
    {
        OrgStatus.Running => "Green", OrgStatus.Waiting => "Yellow", OrgStatus.Asking => "Orange", OrgStatus.Done => "Blue",
        OrgStatus.Exited => "Ghost", _ => "Faint",
    };

    /// <summary>Status dot: running pulses a soft ring, waiting/asking hold a still ring, the rest are plain.</summary>
    static FrameworkElement StatusDot(OrgStatus s)
    {
        var brush = DotOf(s);
        var box = new Grid { Width = 13, Height = 13, Margin = new Thickness(-3, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
        if (s == OrgStatus.Running)
        {
            var ring = new Ellipse { Width = 13, Height = 13, Opacity = 0 };
            ring.SetResourceReference(Shape.FillProperty, brush);
            ring.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(.4, 0, TimeSpan.FromMilliseconds(1400))
                { RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever });
            box.Children.Add(ring);
        }
        else if (s is OrgStatus.Waiting or OrgStatus.Asking)
        {
            var ring = new Ellipse { Width = 13, Height = 13, StrokeThickness = 1.5, Opacity = .45 };
            ring.SetResourceReference(Shape.StrokeProperty, brush);
            box.Children.Add(ring);
        }
        var dot = new Ellipse { Width = 7, Height = 7, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        dot.SetResourceReference(Shape.FillProperty, brush);
        box.Children.Add(dot);
        return box;
    }

    /// <summary>A legend entry as a pill: the accent's tint behind its stripe and label (the phone's count pills).</summary>
    static FrameworkElement Key(string brush, string text)
    {
        var dot = new Border { Width = 3, Height = 11, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(0, 0, 6, 0) };
        dot.SetResourceReference(Border.BackgroundProperty, brush);
        var t = new TextBlock { Text = text, FontSize = 11 };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(dot);
        row.Children.Add(t);
        var pill = new Border { Child = row, CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 2, 9, 2), Margin = new Thickness(8, 0, 0, 0) };
        pill.SetResourceReference(Border.BackgroundProperty, brush + "Tint");
        return pill;
    }
}
