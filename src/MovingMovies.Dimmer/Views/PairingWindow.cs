using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using MovingMovies.Core.Engine;
using QRCoder;

namespace MovingMovies.Dimmer.Views;

/// <summary>
/// The dimmer's window: the QR code for the phone, the same link as text with a Copy button
/// (to send it to the phone over WhatsApp, e-mail, …), and whether the phone is connected.
/// </summary>
public sealed class PairingWindow : Window
{
    private static readonly TimeSpan CopiedFor = TimeSpan.FromSeconds(2);

    private readonly DimmerController _controller;
    private readonly Image _qr = new() { Width = 300, Height = 300 };
    private readonly Border _qrFrame;
    private readonly TextBox _url = new()
    {
        IsReadOnly = true,
        Width = 380,
        FontSize = 12,
        VerticalContentAlignment = VerticalAlignment.Center,
    };
    private readonly Button _copy;
    private readonly TextBlock _status = new() { FontSize = 16, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _details = new() { FontSize = 13, Opacity = 0.7, TextWrapping = TextWrapping.Wrap };
    private readonly ComboBox _screen = new() { MinWidth = 300 };
    private bool _settingScreens;
    private string? _shownUrl;
    private IDisposable? _copiedTimer;
    private DateTime _lastDetails;

    /// <summary>The user picked another screen to dim (its key, see <see cref="Ui.Views.ScreenChoice"/>).</summary>
    public event Action<string>? DimmedScreenChanged;

    public PairingWindow(DimmerController controller)
    {
        _controller = controller;
        Title = "Moving Movies Dimmer";
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        _copy = new Button { Content = "Copy", MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        _copy.Click += async (_, _) => await CopyAsync();
        var newPairing = new Button { Content = "New pairing" };
        ToolTip.SetTip(newPairing, "Forget this pairing and make a new code; the old link stops working.");
        newPairing.Click += (_, _) => _ = Task.Run(() =>
        {
            try
            {
                _controller.NewPairing();
            }
            catch (Exception e)
            {
                Dispatcher.UIThread.Post(() => (_status.Text, _details.Text) = ("Could not make a new pairing.", e.Message));
            }
        });

        // NOTE: A quiet zone of white around the code, which scanners need, also on the dark theme.
        _qrFrame = new Border
        {
            Background = Brushes.White,
            Padding = new Thickness(12),
            CornerRadius = new CornerRadius(6),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = _qr,
        };

        Content = new StackPanel
        {
            Margin = new Thickness(28, 24),
            Spacing = 14,
            Children =
            {
                new TextBlock { Text = "Scan this code with the phone in front of the sofa", FontSize = 18, FontWeight = FontWeight.SemiBold },
                new TextBlock
                {
                    Text = "The phone and this computer must be on the same Wi-Fi.",
                    FontSize = 12, Opacity = 0.65,
                },
                _qrFrame,
                new TextBlock { Text = "Or send this link to the phone:", FontSize = 13 },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _url, _copy } },
                _status,
                _details,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 10,
                    Margin = new Thickness(0, 6, 0, 0),
                    Children =
                    {
                        new TextBlock { Text = "Screen to dim:", VerticalAlignment = VerticalAlignment.Center, FontSize = 13 },
                        _screen,
                    },
                },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { newPairing },
                },
            },
        };

        _screen.SelectionChanged += (_, _) =>
        {
            if (!_settingScreens && _screen.SelectedItem is ScreenItem item) DimmedScreenChanged?.Invoke(item.Key);
        };
        _controller.Changed += () => Dispatcher.UIThread.Post(Refresh);
        _controller.Snapshot += snapshot =>
        {
            // NOTE: About 30 snapshots a second; the window needs two.
            var now = DateTime.UtcNow;
            if (now - _lastDetails < TimeSpan.FromMilliseconds(500)) return;
            _lastDetails = now;
            Dispatcher.UIThread.Post(() => ShowPeople(snapshot));
        };
        Refresh();
    }

    private sealed record ScreenItem(string Key, string Label)
    {
        public override string ToString() => Label;
    }

    /// <summary>The screens to choose from, and the one that is dimmed.</summary>
    public void SetScreens(IReadOnlyList<(string Key, string Label)> screens, string selected)
    {
        _settingScreens = true;
        try
        {
            var items = screens.Select(s => new ScreenItem(s.Key, s.Label)).ToList();
            _screen.ItemsSource = items;
            _screen.SelectedItem = items.FirstOrDefault(i => i.Key == selected) ?? items.FirstOrDefault();
        }
        finally
        {
            _settingScreens = false;
        }
    }

    private void Refresh()
    {
        var url = _controller.Url;
        if (url != _shownUrl)
        {
            _shownUrl = url;
            _url.Text = url ?? "";
            _qr.Source = url is null ? null : QrBitmap(url);
            ResetCopy();
        }

        _qrFrame.Opacity = url is null ? 0.15 : 1;
        _copy.IsEnabled = url is not null;
        (_status.Text, _details.Text) = _controller.Status switch
        {
            DimmerStatus.Starting => ("Starting…", ""),
            DimmerStatus.NoNetwork => ("This computer is not on a network.", "Connect it to the Wi-Fi the phone uses."),
            DimmerStatus.WaitingForPhone => ("Waiting for the phone…", "Open the link on the phone and press Start. The pairing stays good until you make a new one."),
            DimmerStatus.PhoneConnected => ("The phone is connected.", _controller.PhoneDevice ?? ""),
            _ => ("", ""),
        };
    }

    private void ShowPeople(EngineSnapshot snapshot)
    {
        if (_controller.Status != DimmerStatus.PhoneConnected) return;
        _details.Text = snapshot.People.Count == 0
            ? "The phone sees nobody yet."
            : string.Join("\n", snapshot.People.OrderBy(p => p.SeatNumber).Select(p =>
                $"Seat {p.SeatNumber}: energy {p.CreditFraction * 100:F0} %, {p.Reps.Values.Sum():F0} reps"));
    }

    private async Task CopyAsync()
    {
        if (_controller.Url is not { } url || Clipboard is not { } clipboard) return;
        await clipboard.SetTextAsync(url);
        _copy.Content = "Copied";
        _copiedTimer?.Dispose();
        _copiedTimer = DispatcherTimer.RunOnce(ResetCopy, CopiedFor);
    }

    private void ResetCopy()
    {
        _copiedTimer?.Dispose();
        _copiedTimer = null;
        _copy.Content = "Copy";
    }

    private static Bitmap QrBitmap(string url)
    {
        using var data = QRCodeGenerator.GenerateQrCode(url, QRCodeGenerator.ECCLevel.L);
        // NOTE: No quiet zone in the picture; the white frame around it is the quiet zone.
        var png = new PngByteQRCode(data).GetGraphic(10, drawQuietZones: false);
        using var stream = new MemoryStream(png);
        return new Bitmap(stream);
    }
}
