using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
    /// <summary>The open comment box; a redraw waits for it, so the canvas under it is not swapped mid-sentence.</summary>
    Popup? _compose;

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
        if (_compose is { IsOpen: true }) return; // its Closed redraws
        // beside the docked manager: live tabs only, no manager card (its chat is right there), no legend or totals
        var minimal = Minimal;
        var (tree, tabs) = _side.Org(_expanded, liveOnly: minimal);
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
        var minimal = Minimal;
        var flat = n.Kind is OrgKind.Parked or OrgKind.More;
        var chip = n.Kind == OrgKind.Project && n.Dim;
        var title = new TextBlock
        {
            Text = n.Kind == OrgKind.Parked ? "◦ " + n.Title : n.Title, FontSize = flat ? 12 : 13,
            FontWeight = n.Kind is OrgKind.Manager or OrgKind.Project ? FontWeights.SemiBold : FontWeights.Normal,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
            ToolTip = n.Title, // the whole title when the card trims it
        };
        title.SetResourceReference(TextBlock.ForegroundProperty, flat ? "Dim" : "Text");
        var head = new DockPanel { LastChildFill = true };
        if (n.Kind == OrgKind.Comment && n.Comment!.Read)
            head.Children.Add(Glyph("\uE73E", "Green", 10, new Thickness(0, 1, 6, 0)));
        else if (!flat && n.Kind != OrgKind.Project || n.Status == OrgStatus.Waiting)
        {
            var dot = new Ellipse { Width = 7, Height = 7, Margin = new Thickness(0, 1, 7, 0), VerticalAlignment = VerticalAlignment.Center };
            dot.SetResourceReference(Shape.FillProperty, DotOf(n.Status));
            head.Children.Add(dot);
        }
        // right-docked, so before the title: the add-comment glyph (on hover), then the read-comments toggle
        var go = Target(n);
        var talk = CanTalk?.Invoke() == true && OrgFocus.Line(n) is not null;
        // a click talks to the manager about the card, so its tab (or unpark) moves to a hover glyph and a double-click
        FrameworkElement? open = talk && go is not null ? OpenGlyph(n, go) : null;
        if (open is not null) { DockPanel.SetDock(open, Dock.Right); head.Children.Add(open); }
        FrameworkElement? add = n.CanComment ? AddComment(n) : null;
        if (add is not null) { DockPanel.SetDock(add, Dock.Right); head.Children.Add(add); }
        if (n.ReadComments.Count > 0) { var read = ReadToggle(n); DockPanel.SetDock(read, Dock.Right); head.Children.Add(read); }
        if (flat && n.Sub.Length > 0)
        {
            var age = new TextBlock { Text = n.Sub, FontSize = 11, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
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

        var card = new Border
        {
            Child = grid, CornerRadius = new CornerRadius(flat ? 4 : 6),
            // minimal: no outline unless the card needs the user
            BorderThickness = new Thickness(flat || minimal && n.Accent != OrgAccent.Yellow ? 0 : 1),
            Padding = flat ? new Thickness(8, 0, 8, 0) : chip ? new Thickness(10, 4, 12, 4) : new Thickness(10, 7, 12, 7),
            Opacity = chip ? .8 : 1,
            ToolTip = Tip(n),
        };
        var ground = flat ? "Inset" : n.Kind is OrgKind.Session or OrgKind.Comment ? "Card" : "Track";
        card.SetResourceReference(Border.BackgroundProperty, ground);
        card.SetResourceReference(Border.BorderBrushProperty, n.Accent == OrgAccent.Yellow ? "Yellow" : "Line");
        if (add is not null)
        {
            card.MouseEnter += (_, _) => add.Visibility = Visibility.Visible;
            card.MouseLeave += (_, _) => { if (_compose?.PlacementTarget != card || !_compose.IsOpen) add.Visibility = Visibility.Hidden; };
        }
        if (open is not null)
        {
            card.MouseEnter += (_, _) => open.Visibility = Visibility.Visible;
            card.MouseLeave += (_, _) => open.Visibility = Visibility.Hidden;
        }
        if (talk || go is not null)
        {
            card.Cursor = Cursors.Hand;
            card.MouseEnter += (_, _) => card.SetResourceReference(Border.BackgroundProperty, "Ghost");
            card.MouseLeave += (_, _) => card.SetResourceReference(Border.BackgroundProperty, ground);
            if (talk)
            {
                card.ToolTip = "ask the manager about this" + (go is null ? "" : " · double-click: " + (Tip(n) ?? "open"));
                card.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2 && go is not null) { e.Handled = true; go(); } };
                card.MouseLeftButtonUp += (_, e) => { e.Handled = true; Talk?.Invoke(n); };
            }
            else card.MouseLeftButtonUp += (_, e) => { e.Handled = true; go!(); };
        }
        return card;
    }

    /// <summary>The hover glyph that does what a click did before the manager docked: its tab, or unpark.</summary>
    static FrameworkElement OpenGlyph(OrgNode n, Action go)
    {
        var g = Glyph("", "Dim", 12, new Thickness(8, 0, 0, 0));
        g.Visibility = Visibility.Hidden;
        g.Cursor = Cursors.Hand;
        g.ToolTip = n.Kind == OrgKind.Parked ? "unpark in a new tab" : n.Kind == OrgKind.Session ? "go to its tab" : Tip(n) ?? "open";
        g.MouseEnter += (_, _) => g.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        g.MouseLeave += (_, _) => g.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
        g.MouseLeftButtonDown += (_, e) => e.Handled = true;
        g.MouseLeftButtonUp += (_, e) => { e.Handled = true; go(); };
        return g;
    }

    /// <summary>The hover glyph that opens the comment box under its card.</summary>
    FrameworkElement AddComment(OrgNode n)
    {
        var g = Glyph("\uE90A", "Dim", 12, new Thickness(8, 0, 0, 0));
        g.Visibility = Visibility.Hidden;
        g.Cursor = Cursors.Hand;
        g.ToolTip = "comment: the manager reads it at its next idle turn";
        g.MouseEnter += (_, _) => g.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        g.MouseLeave += (_, _) => g.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
        g.MouseLeftButtonDown += (_, e) => e.Handled = true;
        g.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            var card = (FrameworkElement)g.Parent;
            while (card is not Border { Parent: Canvas } && card.Parent is FrameworkElement up) card = up;
            Compose(n, card);
        };
        return g;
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

    /// <summary>The comment box: Enter sends, Shift+Enter is a new line, Esc or a click away closes.</summary>
    void Compose(OrgNode n, FrameworkElement card)
    {
        if (_compose is not null) _compose.IsOpen = false;
        var box = new TextBox
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 54, MaxHeight = 140, FontSize = 12.5,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, BorderThickness = new Thickness(1), Padding = new Thickness(6, 5, 6, 5),
        };
        box.SetResourceReference(Control.BackgroundProperty, "Card");
        box.SetResourceReference(Control.ForegroundProperty, "Text");
        box.SetResourceReference(Control.BorderBrushProperty, "Line");
        box.SetResourceReference(TextBoxBase.CaretBrushProperty, "Text");
        var head = new TextBlock { Text = "comment on " + n.Title, FontSize = 11.5, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 6), TextTrimming = TextTrimming.CharacterEllipsis };
        head.SetResourceReference(TextBlock.ForegroundProperty, "Dim");
        var hint = new TextBlock { Text = "Enter sends · Shift+Enter new line · Esc closes", FontSize = 10.5, Margin = new Thickness(0, 6, 0, 0) };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
        var stack = new StackPanel();
        stack.Children.Add(head);
        stack.Children.Add(box);
        stack.Children.Add(hint);
        var frame = new Border { Child = stack, Padding = new Thickness(10), CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1),
            Width = Math.Max(card.ActualWidth, 280) };
        frame.SetResourceReference(Border.BackgroundProperty, "Track");
        frame.SetResourceReference(Border.BorderBrushProperty, "Line");
        var pop = new Popup { Child = frame, PlacementTarget = card, Placement = PlacementMode.Bottom, VerticalOffset = 4,
            StaysOpen = false, AllowsTransparency = true };
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Escape) { e.Handled = true; pop.IsOpen = false; }
            else if (e.Key == System.Windows.Input.Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0)
            {
                e.Handled = true;
                if (box.Text.Trim().Length == 0) return;
                if (_side?.Comment(n, box.Text) == true) { pop.IsOpen = false; return; }
                box.SetResourceReference(Control.BorderBrushProperty, "Orange");
                hint.Text = "not sent: no manager inbox (tokenchat-manager.json) or it could not be written";
            }
        };
        pop.Opened += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Keyboard.Focus(box));
        pop.Closed += (_, _) =>
        {
            if (_compose == pop) _compose = null;
            // the redraw that waited, and a fresh card without the hover glyph
            Schedule();
        };
        _compose = pop;
        pop.IsOpen = true;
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

    static FrameworkElement Key(string brush, string text)
    {
        var dot = new Border { Width = 3, Height = 11, CornerRadius = new CornerRadius(1.5), Margin = new Thickness(14, 0, 6, 0) };
        dot.SetResourceReference(Border.BackgroundProperty, brush);
        var t = new TextBlock { Text = text, FontSize = 11 };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(dot);
        row.Children.Add(t);
        return row;
    }
}
