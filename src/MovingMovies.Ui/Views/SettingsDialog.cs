using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace MovingMovies.Ui.Views;

public sealed record Choice(string Key, string Label)
{
    public override string ToString() => Label;
}

public sealed record SettingsChoices(
    IReadOnlyList<Choice> Cameras, string Camera,
    IReadOnlyList<Choice> Screens, string DimmedScreen,
    IReadOnlyList<Choice> FeedbackPlaces, string FeedbackPlace,
    IReadOnlyList<Choice> Models, string Model);

public sealed record SettingsOptions(bool Mirror, bool ShowCamera, double ImageBrightness, string Info);

/// <summary>
/// The settings dialog: camera, feedback screen, dimmed (movie) screen, model and display
/// options. Every control has an underlined shortcut letter; changes apply immediately.
/// </summary>
public sealed class SettingsDialog : Window
{
    private readonly ComboBox _camera = Combo();
    private readonly ComboBox _feedbackScreen = Combo();
    private readonly ComboBox _dimmedScreen = Combo();
    private readonly ComboBox _model = Combo();
    private readonly CheckBox _mirror = new() { Content = Widgets.Label("Mi_rror camera (seat order matches the screen)") };
    private readonly CheckBox _showCamera = new() { Content = Widgets.Label("Show camera _image") };
    private readonly Slider _imageBrightness = new() { Minimum = 0.02, Maximum = 0.6, SmallChange = 0.01, LargeChange = 0.05 };
    private readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11, Opacity = 0.6 };
    private readonly TextBlock _message = new()
    {
        TextWrapping = TextWrapping.Wrap,
        FontSize = 14,
        Foreground = new SolidColorBrush(Color.FromRgb(230, 170, 80)),
        Margin = new Thickness(0, 0, 0, 6),
        IsVisible = false,
    };
    private bool _updating;

    public SettingsDialog()
    {
        Title = "Moving Movies – Settings";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        _camera.SelectionChanged += (_, _) => Raise(_camera, k => CameraChanged?.Invoke(k));
        _feedbackScreen.SelectionChanged += (_, _) => Raise(_feedbackScreen, k => FeedbackScreenChanged?.Invoke(k));
        _dimmedScreen.SelectionChanged += (_, _) => Raise(_dimmedScreen, k => DimmedScreenChanged?.Invoke(k));
        _model.SelectionChanged += (_, _) => Raise(_model, k => ModelChanged?.Invoke(k));
        _mirror.IsCheckedChanged += (_, _) => { if (!_updating) MirrorChanged?.Invoke(_mirror.IsChecked == true); };
        _showCamera.IsCheckedChanged += (_, _) => { if (!_updating) ShowCameraChanged?.Invoke(_showCamera.IsChecked == true); };
        _imageBrightness.PropertyChanged += (_, e) =>
        {
            if (e.Property == RangeBase.ValueProperty && !_updating) ImageBrightnessChanged?.Invoke(_imageBrightness.Value);
        };

        var ok = Widgets.Button("_OK", Close, minWidth: 90);
        ok.HorizontalAlignment = HorizontalAlignment.Right;
        ok.IsDefault = true;
        ok.IsCancel = true;

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 6,
            Children =
            {
                _message,
                Caption("_Camera"), _camera,
                Caption("_Dim this screen (movie)"), _dimmedScreen,
                Caption("_Feedback (camera, skeletons, rings)"), _feedbackScreen,
                Caption("Pose _model"), _model,
                Spacer(),
                _mirror,
                _showCamera,
                Caption("Camera image _brightness"), _imageBrightness,
                new TextBlock
                {
                    Text = "While this dialog is open, the movie screen shows the seat slices with their numbers.",
                    TextWrapping = TextWrapping.Wrap, FontSize = 11, Opacity = 0.6, Margin = new Thickness(0, 8, 0, 0),
                },
                _info,
                Spacer(),
                ok,
            },
        };

        // Tunnel so the shortcut letters work even while a combo box has the focus.
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
    }

    public event Action<string>? CameraChanged;
    public event Action<string>? FeedbackScreenChanged;
    public event Action<string>? DimmedScreenChanged;
    public event Action<string>? ModelChanged;
    public event Action<bool>? MirrorChanged;
    public event Action<bool>? ShowCameraChanged;
    public event Action<double>? ImageBrightnessChanged;

    /// <summary>A highlighted note at the top, e.g. why the dialog opened by itself.</summary>
    public void SetMessage(string? message)
    {
        _message.Text = message ?? "";
        _message.IsVisible = !string.IsNullOrWhiteSpace(message);
    }

    public void SetChoices(SettingsChoices c)
    {
        _updating = true;
        try
        {
            Fill(_camera, c.Cameras, c.Camera);
            Fill(_dimmedScreen, c.Screens, c.DimmedScreen);
            Fill(_feedbackScreen, c.FeedbackPlaces, c.FeedbackPlace);
            Fill(_model, c.Models, c.Model);
        }
        finally
        {
            _updating = false;
        }
    }

    public void SetOptions(SettingsOptions o)
    {
        _updating = true;
        try
        {
            _mirror.IsChecked = o.Mirror;
            _showCamera.IsChecked = o.ShowCamera;
            _imageBrightness.Value = o.ImageBrightness;
            _info.Text = o.Info;
        }
        finally
        {
            _updating = false;
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        // An open drop-down keeps its own keys (arrows, type-ahead).
        if (new[] { _camera, _feedbackScreen, _dimmedScreen, _model }.Any(c => c.IsDropDownOpen)) return;

        switch (e.Key)
        {
            case Key.C: Open(_camera); break;
            case Key.F: Open(_feedbackScreen); break;
            case Key.D: Open(_dimmedScreen); break;
            case Key.M: Open(_model); break;
            case Key.R: _mirror.IsChecked = _mirror.IsChecked != true; break;
            case Key.I: _showCamera.IsChecked = _showCamera.IsChecked != true; break;
            case Key.B: _imageBrightness.Focus(); break;
            case Key.O: Close(); break;
            default: return;
        }

        e.Handled = true;
    }

    private static void Open(ComboBox box)
    {
        box.Focus();
        box.IsDropDownOpen = true;
    }

    private void Raise(ComboBox box, Action<string> handler)
    {
        if (_updating || box.SelectedItem is not Choice c) return;
        handler(c.Key);
    }

    private static void Fill(ComboBox box, IReadOnlyList<Choice> items, string selected)
    {
        box.ItemsSource = items;
        box.SelectedItem = items.FirstOrDefault(i => i.Key == selected) ?? items.FirstOrDefault();
    }

    private static ComboBox Combo() => new() { HorizontalAlignment = HorizontalAlignment.Stretch };

    private static TextBlock Caption(string text)
    {
        var label = Widgets.Label(text);
        label.Opacity = 0.75;
        label.Margin = new Thickness(0, 6, 0, 0);
        return label;
    }

    private static Control Spacer() => new Border { Height = 6 };
}
