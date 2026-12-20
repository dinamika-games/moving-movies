using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using MovingMovies.Core.Config;
using MovingMovies.Core.Engine;
using QRCoder;

namespace MovingMovies.Dimmer.Views;

/// <summary>
/// The dimmer's window, with two pages. Until the phone connects: the QR code for the phone,
/// the same link as text with a Copy button (to send it to the phone over WhatsApp, e-mail, …)
/// and the state of the connection. Once it is connected: the people the phone sees, and the
/// options of the dimming (the screen, how dark, how soon, a pause), which apply at once and
/// are saved. The pairing page stays a click away.
/// </summary>
public sealed class DimmerWindow : Window
{
    private static readonly TimeSpan CopiedFor = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan SaveAfter = TimeSpan.FromMilliseconds(600);
    private static readonly IBrush Accent = new SolidColorBrush(Color.FromRgb(230, 170, 80));

    private readonly DimmerController _controller;
    private readonly BrightnessSettings _brightness;
    private readonly Action _save;

    // ---- The pairing page ----
    private readonly Control _pairingPage;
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
    private readonly Button _back;
    private readonly TextBlock _status = new() { FontSize = 16, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _details = new() { FontSize = 13, Opacity = 0.7, TextWrapping = TextWrapping.Wrap };

    // ---- The page while the phone is connected ----
    private readonly Control _connectedPage;
    private readonly TextBlock _phone = new() { FontSize = 12, Opacity = 0.6, TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _people = new() { Spacing = 8 };
    private readonly ComboBox _screen = new() { MinWidth = 260 };
    private readonly Slider _darkest = new() { Minimum = 0, Maximum = 0.6, SmallChange = 0.01, LargeChange = 0.05, Width = 240 };
    private readonly Slider _dimsAfter = new() { Minimum = 5, Maximum = 120, SmallChange = 1, LargeChange = 5, Width = 240 };
    private readonly Slider _fadesOver = new() { Minimum = 1, Maximum = 30, SmallChange = 1, LargeChange = 2, Width = 240 };
    private readonly TextBlock _darkestValue = ValueText();
    private readonly TextBlock _dimsAfterValue = ValueText();
    private readonly TextBlock _fadesOverValue = ValueText();
    private readonly ToggleButton _pause = new() { Content = "Pause dimming", MinWidth = 140, HorizontalContentAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _pausedNote = new()
    {
        Text = "Paused: the movie stays bright, and nobody's energy runs down.",
        FontSize = 12,
        Foreground = Accent,
        TextWrapping = TextWrapping.Wrap,
        IsVisible = false,
    };

    private bool _settingScreens;
    private bool _settingSliders;
    private bool _pairingWanted;
    private string? _shownUrl;
    private IDisposable? _copiedTimer;
    private IDisposable? _saveTimer;
    private DateTime _lastPeople;

    /// <summary>The user picked another screen to dim (its key, see <see cref="Ui.Views.ScreenChoice"/>).</summary>
    public event Action<string>? DimmedScreenChanged;

    /// <summary>The user wants to see the seats on the movie screen.</summary>
    public event Action? ShowSeatsRequested;

    /// <param name="brightness">The dimming options; changed here in place, the engine reads them live.</param>
    /// <param name="save">Saves the settings that hold <paramref name="brightness"/>.</param>
    public DimmerWindow(DimmerController controller, BrightnessSettings brightness, Action save)
    {
        _controller = controller;
        _brightness = brightness;
        _save = save;
        Title = "Moving Movies Dimmer";
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        _copy = new Button { Content = "Copy", MinWidth = 90, HorizontalContentAlignment = HorizontalAlignment.Center };
        _copy.Click += async (_, _) => await CopyAsync();
        _back = new Button { Content = "Back to the dimming" };
        _back.Click += (_, _) =>
        {
            _pairingWanted = false;
            Refresh();
        };
        _pairingPage = PairingPage(out _qrFrame);
        _connectedPage = ConnectedPage();

        _controller.Changed += () => Dispatcher.UIThread.Post(Refresh);
        _controller.Snapshot += snapshot =>
        {
            // NOTE: About 30 snapshots a second; the window needs two.
            var now = DateTime.UtcNow;
            if (now - _lastPeople < TimeSpan.FromMilliseconds(500)) return;
            _lastPeople = now;
            Dispatcher.UIThread.Post(() => ShowPeople(snapshot));
        };
        ShowSliders();
        Refresh();
    }

    private Control PairingPage(out Border qrFrame)
    {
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
        qrFrame = new Border
        {
            Background = Brushes.White,
            Padding = new Thickness(12),
            CornerRadius = new CornerRadius(6),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = _qr,
        };

        return new StackPanel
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
                qrFrame,
                new TextBlock { Text = "Or send this link to the phone:", FontSize = 13 },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _url, _copy } },
                _status,
                _details,
                new DockPanel
                {
                    Margin = new Thickness(0, 6, 0, 0),
                    LastChildFill = false,
                    Children = { Dock(_back, Avalonia.Controls.Dock.Left), Dock(newPairing, Avalonia.Controls.Dock.Right) },
                },
            },
        };
    }

    private Control ConnectedPage()
    {
        var showPairing = new Button { Content = "Show pairing" };
        ToolTip.SetTip(showPairing, "The QR code and the link, e.g. for another phone.");
        showPairing.Click += (_, _) =>
        {
            _pairingWanted = true;
            Refresh();
        };
        var showSeats = new Button { Content = "Show seats" };
        ToolTip.SetTip(showSeats, "Shows the seats with their numbers on the movie screen for a few seconds.");
        showSeats.Click += (_, _) => ShowSeatsRequested?.Invoke();
        var defaults = new Button { Content = "Defaults" };
        ToolTip.SetTip(defaults, "How dark, how soon and how slowly as they were at first.");
        defaults.Click += (_, _) =>
        {
            var d = new BrightnessSettings();
            _brightness.MinBrightness = d.MinBrightness;
            _brightness.MaxCreditSeconds = d.MaxCreditSeconds;
            _brightness.StartCreditSeconds = d.StartCreditSeconds;
            _brightness.FadeOutSeconds = d.FadeOutSeconds;
            ShowSliders();
            SaveSoon();
        };

        _screen.SelectionChanged += (_, _) =>
        {
            if (!_settingScreens && _screen.SelectedItem is ScreenItem item) DimmedScreenChanged?.Invoke(item.Key);
        };
        _darkest.PropertyChanged += (_, e) => OnSlider(e, () => _brightness.MinBrightness = Math.Round(_darkest.Value, 2));
        _dimsAfter.PropertyChanged += (_, e) => OnSlider(e, () =>
        {
            // NOTE: A newcomer starts with a full ring, so both move together.
            _brightness.MaxCreditSeconds = Math.Round(_dimsAfter.Value);
            _brightness.StartCreditSeconds = _brightness.MaxCreditSeconds;
        });
        _fadesOver.PropertyChanged += (_, e) => OnSlider(e, () => _brightness.FadeOutSeconds = Math.Round(_fadesOver.Value));
        _pause.IsCheckedChanged += (_, _) =>
        {
            _controller.Paused = _pause.IsChecked == true;
            _pausedNote.IsVisible = _controller.Paused;
        };

        return new StackPanel
        {
            Margin = new Thickness(28, 24),
            Spacing = 10,
            Width = 520,
            Children =
            {
                new DockPanel
                {
                    LastChildFill = true,
                    Children =
                    {
                        Dock(showPairing, Avalonia.Controls.Dock.Right),
                        new TextBlock { Text = "The phone is connected.", FontSize = 18, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center },
                    },
                },
                _phone,
                Heading("In front of the screen"),
                _people,
                Heading("Dimming"),
                Row("Screen to dim", new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _screen, showSeats } }),
                Row("At its darkest", SliderWith(_darkest, _darkestValue)),
                Row("Dims after", SliderWith(_dimsAfter, _dimsAfterValue)),
                Row("Fades out over", SliderWith(_fadesOver, _fadesOverValue)),
                new TextBlock
                {
                    Text = "Each repetition brings a person's slice of the screen back to full brightness. " +
                           "Without one, it stays bright for the time above, then fades out.",
                    FontSize = 12, Opacity = 0.6, TextWrapping = TextWrapping.Wrap,
                },
                new DockPanel
                {
                    Margin = new Thickness(0, 6, 0, 0),
                    LastChildFill = false,
                    Children = { Dock(_pause, Avalonia.Controls.Dock.Left), Dock(defaults, Avalonia.Controls.Dock.Right) },
                },
                _pausedNote,
            },
        };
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

        bool connected = _controller.Status == DimmerStatus.PhoneConnected;
        if (!connected) _pairingWanted = false;
        _qrFrame.Opacity = url is null ? 0.15 : 1;
        _copy.IsEnabled = url is not null;
        _back.IsVisible = connected;
        _phone.Text = _controller.PhoneDevice ?? "";
        (_status.Text, _details.Text) = _controller.Status switch
        {
            DimmerStatus.Starting => ("Starting…", ""),
            DimmerStatus.NoNetwork => ("This computer is not on a network.", "Connect it to the Wi-Fi the phone uses."),
            DimmerStatus.WaitingForPhone => ("Waiting for the phone…", "Open the link on the phone and press Start. The pairing stays good until you make a new one."),
            DimmerStatus.PhoneConnected => ("The phone is connected.", _controller.PhoneDevice ?? ""),
            _ => ("", ""),
        };

        var page = connected && !_pairingWanted ? _connectedPage : _pairingPage;
        if (!ReferenceEquals(Content, page))
        {
            if (page == _connectedPage) ShowPeople(_controller.Current);
            Content = page;
        }
    }

    private void ShowPeople(EngineSnapshot snapshot)
    {
        _people.Children.Clear();
        if (snapshot.People.Count == 0)
        {
            _people.Children.Add(new TextBlock
            {
                Text = _controller.FramesReceived == 0
                    ? "Waiting for the first poses: press Start on the phone."
                    : "The phone sees nobody yet. Point it at the sofa.",
                FontSize = 13,
                Opacity = 0.7,
                TextWrapping = TextWrapping.Wrap,
            });
            return;
        }

        foreach (var p in snapshot.People.OrderBy(p => p.SeatNumber))
        {
            _people.Children.Add(new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("70,*,190"),
                Children =
                {
                    new TextBlock { Text = $"Seat {p.SeatNumber}", FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center },
                    Column(new ProgressBar
                    {
                        Minimum = 0, Maximum = 1, Value = p.CreditFraction, Height = 10, MinWidth = 120,
                        VerticalAlignment = VerticalAlignment.Center, Foreground = Accent,
                    }, 1),
                    Column(new TextBlock
                    {
                        Text = $"{p.Reps.Values.Sum():F0} reps · screen {p.Brightness * 100:F0} %",
                        FontSize = 12, Opacity = 0.75, Margin = new Thickness(12, 0, 0, 0),
                        VerticalAlignment = VerticalAlignment.Center,
                    }, 2),
                },
            });
        }
    }

    private void ShowSliders()
    {
        _settingSliders = true;
        try
        {
            _darkest.Value = _brightness.MinBrightness;
            _dimsAfter.Value = _brightness.MaxCreditSeconds;
            _fadesOver.Value = _brightness.FadeOutSeconds;
        }
        finally
        {
            _settingSliders = false;
        }

        ShowSliderValues();
    }

    private void ShowSliderValues()
    {
        _darkestValue.Text = _brightness.MinBrightness <= 0 ? "black" : $"{_brightness.MinBrightness * 100:F0} % bright";
        _dimsAfterValue.Text = $"{_brightness.MaxCreditSeconds:F0} s without moving";
        _fadesOverValue.Text = $"{_brightness.FadeOutSeconds:F0} s";
    }

    private void OnSlider(AvaloniaPropertyChangedEventArgs e, Action apply)
    {
        if (e.Property != RangeBase.ValueProperty || _settingSliders) return;
        apply();
        ShowSliderValues();
        SaveSoon();
    }

    /// <summary>Saves once the slider rests, not on every step of a drag.</summary>
    private void SaveSoon()
    {
        _saveTimer?.Dispose();
        _saveTimer = DispatcherTimer.RunOnce(() =>
        {
            _saveTimer = null;
            _save();
        }, SaveAfter);
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_saveTimer is not null)
        {
            _saveTimer.Dispose();
            _save();
        }

        base.OnClosed(e);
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

    private static TextBlock ValueText() => new() { FontSize = 12, Opacity = 0.75, VerticalAlignment = VerticalAlignment.Center, MinWidth = 150 };

    private static TextBlock Heading(string text) => new()
    {
        Text = text,
        FontSize = 13,
        FontWeight = FontWeight.SemiBold,
        Opacity = 0.6,
        Margin = new Thickness(0, 10, 0, 0),
    };

    private static Control Row(string label, Control control) => new Grid
    {
        ColumnDefinitions = new ColumnDefinitions("120,*"),
        Children =
        {
            new TextBlock { Text = label, FontSize = 13, VerticalAlignment = VerticalAlignment.Center },
            Column(control, 1),
        },
    };

    private static Control SliderWith(Slider slider, TextBlock value) =>
        new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { slider, value } };

    private static T Column<T>(T control, int column) where T : Control
    {
        Grid.SetColumn(control, column);
        return control;
    }

    private static T Dock<T>(T control, Dock dock) where T : Control
    {
        DockPanel.SetDock(control, dock);
        return control;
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
