using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using MovingMovies.Ui.Views;

namespace MovingMovies.App.Views;

/// <summary>
/// The laptop window: the dark feedback picture plus a dim row of buttons. Every action is a
/// button; the underlined letter is an optional keyboard shortcut. Settings open as a dialog.
/// </summary>
public sealed class FeedbackWindow : Window
{
    private readonly Button _pause;
    private readonly Button _camera;
    private readonly Button _fullScreen;
    private SettingsDialog? _dialog;
    private ConfirmQuitDialog? _confirmQuit;
    private bool _quitConfirmed;
    private SettingsChoices? _choices;
    private SettingsOptions? _options;

    public FeedbackWindow()
    {
        Title = "Moving Movies";
        Background = Brushes.Black;
        Width = 1100;
        Height = 700;
        WindowStartupLocation = WindowStartupLocation.Manual;

        _pause = Widgets.Button("_Pause", () => PauseToggled?.Invoke(), minWidth: 90);
        _camera = Widgets.Button("_Hide camera", () => ShowCameraChanged?.Invoke(!View!.ShowCamera), minWidth: 120);
        _fullScreen = Widgets.Button("_Full screen", ToggleFullScreen, minWidth: 110);
        var settings = Widgets.Button("_Settings…", () => OpenSettings(), minWidth: 100);
        var quit = Widgets.Button("_Quit…", AskQuit, minWidth: 80);

        var toolbar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(8),
            Opacity = 0.45,
            Children = { _pause, _camera, _fullScreen, settings, quit },
        };

        View = new FeedbackView();
        Content = new Grid { Children = { View, toolbar } };
        KeyDown += OnKeyDown;

        // Closing the window (title bar, Alt+F4, …) asks first, so one stray click cannot end it.
        Closing += (_, e) =>
        {
            if (_quitConfirmed) return;
            e.Cancel = true;
            AskQuit();
        };
    }

    /// <summary>Asks "Do you really want to quit?" and closes the window if confirmed.</summary>
    public async void AskQuit()
    {
        if (_confirmQuit is not null)
        {
            _confirmQuit.Activate();
            return;
        }

        _confirmQuit = new ConfirmQuitDialog();
        bool quit;
        try
        {
            quit = await _confirmQuit.ShowDialog<bool>(this);
        }
        finally
        {
            _confirmQuit = null;
        }

        if (!quit) return;
        _quitConfirmed = true;
        Close();
    }

    public FeedbackView View { get; }

    public bool SettingsOpen => _dialog is not null;

    public event Action<string>? CameraChanged;
    public event Action<string>? FeedbackScreenChanged;
    public event Action<string>? DimmedScreenChanged;
    public event Action<string>? ModelChanged;
    public event Action<bool>? MirrorChanged;
    public event Action<bool>? ShowCameraChanged;
    public event Action<double>? ImageBrightnessChanged;
    public event Action? PauseToggled;
    public event Action? SettingsOpened;

    /// <summary>Raised when the settings dialog was closed.</summary>
    public event Action? SettingsClosed;

    public void SetChoices(SettingsChoices choices)
    {
        _choices = choices;
        _dialog?.SetChoices(choices);
    }

    public void SetOptions(SettingsOptions options)
    {
        _options = options;
        _dialog?.SetOptions(options);
        Widgets.SetLabel(_camera, options.ShowCamera ? "_Hide camera" : "S_how camera");
    }

    public void SetPaused(bool paused)
    {
        Widgets.SetLabel(_pause, paused ? "Resume (_P)" : "_Pause");
    }

    public async void OpenSettings(string? message = null)
    {
        if (_dialog is not null)
        {
            _dialog.Activate();
            return;
        }

        SettingsOpened?.Invoke(); // lets the controller refresh cameras and screens first
        var dialog = new SettingsDialog();
        dialog.SetMessage(message);
        if (_choices is not null) dialog.SetChoices(_choices);
        if (_options is not null) dialog.SetOptions(_options);
        dialog.CameraChanged += k => CameraChanged?.Invoke(k);
        dialog.FeedbackScreenChanged += k => FeedbackScreenChanged?.Invoke(k);
        dialog.DimmedScreenChanged += k => DimmedScreenChanged?.Invoke(k);
        dialog.ModelChanged += k => ModelChanged?.Invoke(k);
        dialog.MirrorChanged += v => MirrorChanged?.Invoke(v);
        dialog.ShowCameraChanged += v => ShowCameraChanged?.Invoke(v);
        dialog.ImageBrightnessChanged += v => ImageBrightnessChanged?.Invoke(v);

        _dialog = dialog;
        try
        {
            await dialog.ShowDialog(this);
        }
        finally
        {
            _dialog = null;
        }

        SettingsClosed?.Invoke();
    }

    private void ToggleFullScreen()
    {
        bool full = WindowState == WindowState.FullScreen;
        WindowState = full ? WindowState.Maximized : WindowState.FullScreen;
        Widgets.SetLabel(_fullScreen, full ? "_Full screen" : "Exit _full screen");
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.P:
            case Key.Space:
                PauseToggled?.Invoke();
                break;
            case Key.H:
                ShowCameraChanged?.Invoke(!View.ShowCamera);
                break;
            case Key.F:
            case Key.F11:
                ToggleFullScreen();
                break;
            case Key.S:
                OpenSettings();
                break;
            case Key.Escape:
            case Key.Q:
                AskQuit();
                break;
            default:
                return;
        }

        e.Handled = true;
    }
}
