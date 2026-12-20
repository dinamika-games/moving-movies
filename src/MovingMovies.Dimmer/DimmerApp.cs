using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using MovingMovies.Dimmer.Views;

namespace MovingMovies.Dimmer;

public sealed class DimmerApp : Application
{
    /// <summary>Set by Program before the app starts.</summary>
    internal static DimmerController? Controller { get; set; }

    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        RequestedThemeVariant = ThemeVariant.Dark;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new PairingWindow(Controller ?? throw new InvalidOperationException("No controller."));
        }

        base.OnFrameworkInitializationCompleted();
    }
}
