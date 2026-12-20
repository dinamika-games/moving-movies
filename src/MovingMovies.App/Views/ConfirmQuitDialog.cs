using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using MovingMovies.Ui.Views;

namespace MovingMovies.App.Views;

/// <summary>
/// "Do you really want to quit?" — returns true to quit. Esc confirms, so pressing Esc twice
/// in the feedback window quits; Cancel is the default button for Enter.
/// </summary>
public sealed class ConfirmQuitDialog : Window
{
    public ConfirmQuitDialog()
    {
        Title = "Moving Movies";
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var quit = Widgets.Button("_Quit", () => Close(true), minWidth: 120);
        var cancel = Widgets.Button("_Cancel", () => Close(false), minWidth: 120);
        foreach (var b in new[] { quit, cancel })
        {
            b.Height = 38;
            b.FontSize = 15;
            b.CornerRadius = new CornerRadius(6);
        }

        // Quit is the destructive choice: a muted red. Cancel is the default (Enter): accent.
        quit.Background = new SolidColorBrush(Color.FromRgb(150, 45, 40));
        quit.Foreground = Brushes.White;
        cancel.Classes.Add("accent");
        cancel.IsDefault = true;

        Content = new StackPanel
        {
            Margin = new Thickness(28, 24),
            Spacing = 14,
            MinWidth = 340,
            Children =
            {
                new TextBlock { Text = "Do you really want to quit?", FontSize = 18, FontWeight = FontWeight.SemiBold },
                new TextBlock
                {
                    Text = "Press Esc again to quit, or Enter to keep watching.",
                    FontSize = 12, Opacity = 0.65,
                },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Spacing = 10,
                    Margin = new Thickness(0, 8, 0, 0),
                    Children = { quit, cancel },
                },
            },
        };

        AddHandler(KeyDownEvent, (_, e) =>
        {
            switch (e.Key)
            {
                case Key.Escape:
                case Key.Q:
                    Close(true);
                    break;
                case Key.C:
                    Close(false);
                    break;
                default:
                    return;
            }

            e.Handled = true;
        }, RoutingStrategies.Tunnel);

        Opened += (_, _) => cancel.Focus();
    }
}
