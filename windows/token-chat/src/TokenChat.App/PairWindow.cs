using System.IO;
using System.Net;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QRCoder;

namespace TokenChat.App;

/// <summary>Pairing a phone. Shows a QR code that the TokenChat Remote app scans
/// (<c>tokenchat://pair?n=&lt;pc&gt;&amp;c=&lt;code&gt;&amp;h=&lt;host:port&gt;...</c>, the Tailscale address first), the code in
/// large digits for typing, and the page's addresses for a browser. It follows the code as it rotates. One at a time.</summary>
sealed class PairWindow : Window
{
    static PairWindow? _open;
    readonly RemoteServer _remote;
    readonly Image _qr = new() { Width = 264, Height = 264, Stretch = Stretch.Uniform };
    readonly TextBlock _code = new() { FontSize = 40, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 0) };
    readonly TextBox _urls = new()
    {
        IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent,
        TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 14, 0, 0),
    };
    readonly TextBlock _hint = new() { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 12, 0, 0), MaxWidth = 300 };

    public static void ShowFor(RemoteServer remote, Window owner)
    {
        if (_open is { } w) { w.Refresh(); w.Activate(); return; }
        _open = new PairWindow(remote);
        if (owner.IsVisible) _open.Owner = owner;
        _open.Show();
        _open.Activate();
    }

    PairWindow(RemoteServer remote)
    {
        _remote = remote;
        Title = "TokenChat · pair a phone";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SetResourceReference(BackgroundProperty, "Card");
        SetResourceReference(ForegroundProperty, "Text");
        SetResourceReference(FontFamilyProperty, "Ui");
        _code.SetResourceReference(TextBlock.FontFamilyProperty, "Mono");
        _urls.SetResourceReference(ForegroundProperty, "Dim");
        _urls.SetResourceReference(FontFamilyProperty, "Mono");
        RenderOptions.SetBitmapScalingMode(_qr, BitmapScalingMode.NearestNeighbor);

        TextBlock Line(string text, string brush, double size = 13, double top = 0)
        {
            var t = new TextBlock { Text = text, FontSize = size, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, top, 0, 0) };
            t.SetResourceReference(TextBlock.ForegroundProperty, brush);
            return t;
        }
        var title = Line("Pair a phone", "Text", 18);
        title.FontWeight = FontWeights.SemiBold;
        var close = new Button { Content = "Close", Padding = new Thickness(18, 4, 18, 4), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0), IsCancel = true };
        close.Click += (_, _) => Close();
        Content = new StackPanel
        {
            Margin = new Thickness(28, 22, 28, 20),
            Children =
            {
                title,
                Line("Scan with TokenChat Remote", "Faint", 13, 4),
                // dark on white whatever the theme: scanners want the contrast and the quiet zone
                new Border { Background = Brushes.White, CornerRadius = new CornerRadius(10), Padding = new Thickness(10), Margin = new Thickness(0, 16, 0, 0),
                             HorizontalAlignment = HorizontalAlignment.Center, Child = _qr },
                _code,
                Line("or type this code · it changes after each pairing", "Faint", 12, 2),
                _urls,
                _hint,
                close,
            },
        };
        _remote.CodeChanged += Refresh;
        Closed += (_, _) => { _remote.CodeChanged -= Refresh; _open = null; };
        Refresh();
    }

    void Refresh()
    {
        if (!_remote.IsOn) { Close(); return; }
        var hosts = Hosts();
        var code = _remote.Code;
        var payload = $"tokenchat://pair?n={Uri.EscapeDataString(Environment.MachineName)}&c={code}"
                      + string.Concat(hosts.Select(h => $"&h={Uri.EscapeDataString(h.HostPort)}"));
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(payload, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(data).GetGraphic(8);
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = new MemoryStream(png);
        bmp.EndInit();
        bmp.Freeze();
        _qr.Source = bmp;
        _code.Text = $"{code[..3]} {code[3..]}";
        _urls.Text = string.Join("\n", hosts.Select(h => $"http://{h.HostPort}/"));
        var tailnet = hosts.Any(h => h.Tailnet);
        _hint.Text = tailnet
            ? "The Tailscale address comes first, so the phone reaches this PC from anywhere."
            : "No Tailscale address on this PC, so the phone reaches it only on this Wi-Fi. Install Tailscale on both to connect from anywhere.";
        _hint.SetResourceReference(TextBlock.ForegroundProperty, tailnet ? "Faint" : "Yellow");
    }

    /// <summary>The page's addresses as host:port, the tailnet's (100.64.0.0/10) first.</summary>
    static List<(string HostPort, bool Tailnet)> Hosts() =>
        [.. RemoteServer.Urls()
            .Select(u => new Uri(u))
            .Select(u => (HostPort: $"{u.Host}:{u.Port}", Tailnet: IPAddress.TryParse(u.Host, out var ip) && ip.GetAddressBytes() is [100, >= 64 and <= 127, ..]))
            .OrderByDescending(h => h.Tailnet)];
}
