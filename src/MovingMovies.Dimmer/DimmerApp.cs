using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using MovingMovies.Core.Config;
using MovingMovies.Dimmer.Views;
using MovingMovies.Ui.Views;

namespace MovingMovies.Dimmer;

/// <summary>
/// The dimmer's window (pairing, then the dimming), and the overlay that dims the movie
/// screen: per person, the slice of the screen in front of their seat, by how much they moved
/// lately (as in the webcam app). Closing the window quits, overlay and all.
/// </summary>
public sealed class DimmerApp : Application
{
    /// <summary>After the screen to dim changed, how long the overlay shows the seats on it.</summary>
    private static readonly TimeSpan IdentifyFor = TimeSpan.FromSeconds(3);

    /// <summary>Set by Program before the app starts.</summary>
    internal static DimmerController? Controller { get; set; }

    /// <summary>Set by Program before the app starts; the screen to dim is saved there.</summary>
    internal static (Settings Settings, string Path)? SettingsFile { get; set; }

    // NOTE: Made once the framework is up, like the webcam app's, not with the application.
    private OverlayWindow _overlay = null!;
    private DispatcherTimer? _timer;
    private DateTime _identifyUntil;
    private DateTime _lastRaise;

    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = ThemeVariant.Dark;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var controller = Controller ?? throw new InvalidOperationException("No controller.");
            var (settings, path) = SettingsFile ?? throw new InvalidOperationException("No settings.");
            _overlay = new OverlayWindow();
            var window = new DimmerWindow(controller, settings.Brightness, () => settings.Save(path));
            desktop.MainWindow = window;
            // NOTE: The overlay is a window too: by default it would keep the app (and its
            // grip on the mouse, where it steps aside) alive after the main window closed.
            desktop.ShutdownMode = Avalonia.Controls.ShutdownMode.OnMainWindowClose;

            void Place()
            {
                var screens = window.Screens;
                window.SetScreens(
                    ScreenChoice.List(screens).Select(s => (s.Key, ScreenChoice.Label(s.Key, s.Screen))).ToList(),
                    ScreenChoice.KeyOf(screens, ScreenChoice.Resolve(screens, settings.DimmedScreen, preferSecondary: true)));
                if (ScreenChoice.Resolve(screens, settings.DimmedScreen, preferSecondary: true) is { } screen) _overlay.PlaceOn(screen);
            }

            window.Opened += (_, _) =>
            {
                Place();
                _overlay.ShowOverlay();
                _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) => Tick(controller));
                _timer.Start();
            };
            window.Screens.Changed += (_, _) => Place();
            window.DimmedScreenChanged += key =>
            {
                settings.DimmedScreen = key;
                settings.Save(path);
                Place();
                _identifyUntil = DateTime.UtcNow + IdentifyFor;
            };
            window.ShowSeatsRequested += () => _identifyUntil = DateTime.UtcNow + IdentifyFor;
            desktop.Exit += (_, _) =>
            {
                _timer?.Stop();
                _overlay.Close();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void Tick(DimmerController controller)
    {
        var now = DateTime.UtcNow;
        // NOTE: Re-raised now and then, so that a player that goes full screen later stays below.
        if (now - _lastRaise > TimeSpan.FromSeconds(1))
        {
            _lastRaise = now;
            _overlay.KeepOnTop();
        }

        _overlay.Update(controller.Current, identify: now < _identifyUntil);
    }
}
