using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using MovingMovies.Ui.Platform;
using MovingMovies.Core.Engine;

namespace MovingMovies.Ui.Views;

/// <summary>
/// Borderless, transparent, always-on-top window covering the movie screen. Each person's
/// slice gets a black veil with opacity 1 − brightness. Mouse input passes through; where the
/// desktop cannot do that (see <see cref="StepsAside"/>), the window steps aside instead.
/// </summary>
public sealed class OverlayWindow : Window
{
    private readonly DimView _view = new();

    /// <summary>The feedback drawn faintly in a corner, when it shares the movie screen.</summary>
    private readonly FeedbackView _feedback = new()
    {
        IsHitTestVisible = false,
        IsVisible = false,
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom,
        Margin = new Thickness(0, 0, 24, 24),
    };
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private PixelPoint _home;
    private double _asideUntil = double.NegativeInfinity;

    /// <summary>How long the overlay stays out of the way after the mouse moved over it.</summary>
    public const double StepAsideSeconds = 3;

    /// <summary>
    /// True under a Wayland desktop, where the overlay runs through XWayland: GNOME 42 with
    /// XWayland 22 ignores the click-through (empty input shape) of X11 windows, so the overlay
    /// would swallow every click on the movie screen. There it moves out of the way as soon as
    /// the mouse moves over it, and comes back <see cref="StepAsideSeconds"/> later; keyboard
    /// focus stays with the window that was clicked, as the overlay never takes focus.
    /// The environment variable <c>MOVING_MOVIES_OVERLAY</c> overrides it: <c>click-through</c>
    /// (newer desktops may honour the empty input shape) or <c>step-aside</c>.
    /// </summary>
    public static bool StepsAside { get; } = Environment.GetEnvironmentVariable("MOVING_MOVIES_OVERLAY") switch
    {
        "click-through" => false,
        "step-aside" => true,
        _ => OperatingSystem.IsLinux() && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")),
    };

    /// <summary>Whether the overlay is out of the way right now.</summary>
    public bool IsAside => _clock.Elapsed.TotalSeconds < _asideUntil;

    public OverlayWindow()
    {
        Title = "Moving Movies – dimmer";
        WindowDecorations = WindowDecorations.None;
        CanResize = false;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        IsHitTestVisible = StepsAside;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        TransparencyBackgroundFallback = Brushes.Transparent;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Content = new Panel { Children = { _view, _feedback } };

        if (StepsAside)
        {
            _view.IsHitTestVisible = false;
            PointerMoved += (_, e) => OnPointer(e.GetPosition(this), pressed: false);
            PointerPressed += (_, e) => OnPointer(e.GetPosition(this), pressed: true);
            PointerWheelChanged += (_, e) => OnPointer(e.GetPosition(this), pressed: true);
            NativeStatus = "steps aside for the mouse (Wayland)";
        }
        else
        {
            Opened += (_, _) =>
            {
                NativeStatus = OverlayNative.Apply(this);
                if (NativeStatus is not null) Console.Error.WriteLine($"Overlay click-through not applied: {NativeStatus}");
            };
        }
    }

    /// <summary>
    /// Steps aside on a click, or when the mouse really moves: coming back under a resting
    /// pointer also produces pointer events, which must not send the overlay away again.
    /// </summary>
    private void OnPointer(Point position, bool pressed)
    {
        var last = _lastPointer;
        _lastPointer = position;
        if (IsAside) return;
        if (pressed)
        {
            StepAside();
            return;
        }

        if (last is { } p && Math.Abs(p.X - position.X) + Math.Abs(p.Y - position.Y) > 4) StepAside();
    }

    private Point? _lastPointer;

    /// <summary>Moves the overlay off all screens for <see cref="StepAsideSeconds"/>.</summary>
    private void StepAside()
    {
        bool wasAside = IsAside;
        _asideUntil = _clock.Elapsed.TotalSeconds + StepAsideSeconds;
        if (!wasAside) Position = new PixelPoint(-30000, -30000);
    }

    /// <summary>Shows the overlay, applying the native tweaks that must happen before mapping.</summary>
    public void ShowOverlay()
    {
        var status = OverlayNative.Prepare(this);
        if (status is not null) Console.Error.WriteLine($"Overlay override-redirect not applied: {status}");
        Show();
    }

    /// <summary>Re-raise periodically so windows raised later (e.g. a player going full screen) stay below.</summary>
    public void KeepOnTop() => OverlayNative.Raise(this, clickThrough: !StepsAside);

    /// <summary>Null when the native tweaks were applied, otherwise the reason they were not.</summary>
    public string? NativeStatus { get; private set; }

    public void PlaceOn(Screen screen)
    {
        var b = screen.Bounds;
        _home = b.Position;
        if (!IsAside) Position = b.Position;
        Width = b.Width / screen.Scaling;
        Height = b.Height / screen.Scaling;
    }

    /// <summary>
    /// Shows the feedback faintly in the bottom-right corner (a fifth of the screen wide) with
    /// the given opacity, or hides it (opacity null).
    /// </summary>
    public void ShowFeedback(double? opacity)
    {
        _feedback.IsVisible = opacity is not null;
        _feedback.Opacity = Math.Clamp(opacity ?? 0, 0.02, 1);
    }

    /// <summary>The corner feedback view, to be fed like the one in the feedback window.</summary>
    public FeedbackView CornerFeedback => _feedback;

    public void Update(EngineSnapshot snapshot, bool identify)
    {
        if (_feedback.IsVisible)
        {
            double w = Math.Max(160, Bounds.Width * 0.2);
            _feedback.Width = w;
            _feedback.Height = w * 9 / 16;
            _feedback.Snapshot = snapshot;
            _feedback.InvalidateVisual();
        }

        if (!IsAside && Position != _home)
        {
            // Back after stepping aside. The pointer has moved meanwhile, so forget where it was.
            _lastPointer = null;
            Position = _home;
        }
        _view.Snapshot = snapshot;
        _view.Identify = identify;
        _view.InvalidateVisual();
    }

    private sealed class DimView : Control
    {
        private static readonly Typeface Face = new(FontFamily.Default, FontStyle.Normal, FontWeight.Bold);

        public EngineSnapshot Snapshot { get; set; } = EngineSnapshot.Empty;

        /// <summary>Shows seat numbers and slice borders (while the settings panel is open).</summary>
        public bool Identify { get; set; }

        public override void Render(DrawingContext context)
        {
            var size = Bounds.Size;
            // Paint something on every pixel so some compositors keep the window mapped.
            context.FillRectangle(new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)), new Rect(size));

            int seat = 0;
            foreach (var (slice, brightness) in Snapshot.Slices)
            {
                seat++;
                var rect = new Rect(slice.X0 * size.Width, 0, slice.Width * size.Width, size.Height);
                byte alpha = (byte)Math.Round(Math.Clamp(1 - brightness, 0, 1) * 255);
                if (alpha > 0) context.FillRectangle(new SolidColorBrush(Color.FromArgb(alpha, 0, 0, 0)), rect);

                if (Identify)
                {
                    context.DrawRectangle(new Pen(new SolidColorBrush(Color.FromArgb(160, 255, 170, 0)), 4), rect.Deflate(2));
                    string label = Snapshot.People.Count == 0 ? "nobody detected" : seat.ToString();
                    var text = new FormattedText(label, System.Globalization.CultureInfo.CurrentCulture,
                        FlowDirection.LeftToRight, Face, 72, new SolidColorBrush(Color.FromArgb(200, 255, 170, 0)));
                    context.DrawText(text, new Point(rect.X + (rect.Width - text.Width) / 2, 40));
                }
            }
        }
    }
}
