using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using TokenChat.Core.Transcript;

namespace TokenChat.App;

/// <summary>Readability pass over a rendered reply, after MdXaml builds its FlowDocument (and again on every streamed
/// re-render): a reply's opening plain paragraph becomes the lead, a touch larger, so the answer stands out from the
/// body. (Bold-only lines are already headings: ReplyText.Tidy rewrites them to ###.)</summary>
public static class ReplyShape
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(ReplyShape), new PropertyMetadata(false, OnEnabled));

    public static bool GetEnabled(DependencyObject d) => (bool)d.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject d, bool value) => d.SetValue(EnabledProperty, value);

    static readonly DependencyPropertyDescriptor DocumentDescriptor =
        DependencyPropertyDescriptor.FromProperty(FlowDocumentScrollViewer.DocumentProperty, typeof(FlowDocumentScrollViewer));

    static void OnEnabled(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FlowDocumentScrollViewer viewer || e.NewValue is not true) return;
        // Subscribe while loaded only: the descriptor holds a strong reference to the viewer.
        viewer.Loaded += (_, _) => { DocumentDescriptor.AddValueChanged(viewer, Changed); Lead(viewer.Document); };
        viewer.Unloaded += (_, _) => DocumentDescriptor.RemoveValueChanged(viewer, Changed);
    }

    static void Changed(object? sender, EventArgs e) => Lead((sender as FlowDocumentScrollViewer)?.Document);

    static void Lead(FlowDocument? doc)
    {
        // only when the reply opens with prose: a heading, list or code block first means there is no lead
        if (doc?.Blocks.FirstBlock is not Paragraph p || p.Tag is not null) return;
        p.FontSize = doc.FontSize + 1;
        p.Margin = new Thickness(0, 2, 0, 12);
    }

    /// <summary>File paths (~/..., C:/..., /c/...) in the rendered reply become short "name:line" chips: full path in
    /// the tooltip, a click copies it. Runs after every render, as Lead does.</summary>
    public static readonly DependencyProperty PathsProperty = DependencyProperty.RegisterAttached(
        "Paths", typeof(bool), typeof(ReplyShape), new PropertyMetadata(false, OnPaths));

    public static bool GetPaths(DependencyObject d) => (bool)d.GetValue(PathsProperty);
    public static void SetPaths(DependencyObject d, bool value) => d.SetValue(PathsProperty, value);

    static void OnPaths(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FlowDocumentScrollViewer viewer || e.NewValue is not true) return;
        viewer.Loaded += (_, _) => { DocumentDescriptor.AddValueChanged(viewer, PathsChanged); Chips(viewer.Document); };
        viewer.Unloaded += (_, _) => DocumentDescriptor.RemoveValueChanged(viewer, PathsChanged);
    }

    static void PathsChanged(object? sender, EventArgs e) => Chips((sender as FlowDocumentScrollViewer)?.Document);

    static void Chips(FlowDocument? doc)
    {
        if (doc is null) return;
        var runs = new List<Run>();
        foreach (var b in doc.Blocks) Collect(b, runs);
        foreach (var run in runs) Split(run);
    }

    static void Collect(Block b, List<Run> runs)
    {
        switch (b)
        {
            case Paragraph p: Collect(p.Inlines, runs); break;
            case List l: foreach (var li in l.ListItems) foreach (var x in li.Blocks) Collect(x, runs); break;
            case Section s: foreach (var x in s.Blocks) Collect(x, runs); break;
        }
    }

    static void Collect(InlineCollection inlines, List<Run> runs)
    {
        foreach (var i in inlines)
            if (i is Run r) runs.Add(r);
            else if (i is Span sp) Collect(sp.Inlines, runs);
    }

    /// <summary>The same chips in a TextBlock's inlines (InlineText: Done and You do items).</summary>
    public static void Chips(TextBlock block)
    {
        var runs = new List<Run>();
        Collect(block.Inlines, runs);
        foreach (var run in runs) Split(run);
    }

    static InlineCollection? Owner(Run run) => run.Parent switch
    {
        Paragraph p => p.Inlines, Span s => s.Inlines, TextBlock t => t.Inlines, _ => null,
    };

    static void Split(Run run)
    {
        var text = run.Text;
        var hits = PathChips.Find(text);
        if (hits.Count == 0 || Owner(run) is not { } owner) return;
        var at = 0;
        var anchor = (Inline)run;
        void After(Inline x) { owner.InsertAfter(anchor, x); anchor = x; }
        foreach (var h in hits)
        {
            if (h.Start > at) After(new Run(text[at..h.Start]));
            After(new InlineUIContainer(Chip(h, run.FontSize)) { BaselineAlignment = BaselineAlignment.Center });
            at = h.Start + h.Length;
        }
        if (at < text.Length) After(new Run(text[at..]));
        owner.Remove(run);
    }

    static Border Chip(PathChips.Hit h, double size)
    {
        var chip = new Border
        {
            Background = (System.Windows.Media.Brush)Application.Current.FindResource("Sel"),
            CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 0, 5, 1), Cursor = Cursors.Hand,
            ToolTip = h.Path + "  (click to copy)",
            Child = new TextBlock { Text = h.Label, FontSize = Math.Max(10, size - 1), FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                Foreground = (System.Windows.Media.Brush)Application.Current.FindResource("Text") },
        };
        chip.MouseLeftButtonUp += (_, e) => { try { Clipboard.SetText(h.Path); } catch (System.Runtime.InteropServices.COMException) { } e.Handled = true; };
        return chip;
    }
}
