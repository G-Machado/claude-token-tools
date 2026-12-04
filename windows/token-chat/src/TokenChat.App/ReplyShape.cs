using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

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
}
