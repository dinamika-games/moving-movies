using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform;
using Avalonia.Threading;
using MovingMovies.App.Processing;
using MovingMovies.App.Views;
using MovingMovies.Core.Config;
using MovingMovies.Core.Engine;
using MovingMovies.Core.Pose;
using MovingMovies.Ui.Views;
using MovingMovies.Vision.Camera;
using MovingMovies.Vision.Pose;

namespace MovingMovies.App;

/// <summary>Owns the settings, camera, pose worker, engine and both windows.</summary>
public sealed class AppController
{
    private readonly Settings _settings;
    private readonly MotionEngine _engine;
    private readonly PoseWorker _worker;
    private readonly CameraService _camera = new();
    private readonly OverlayWindow _overlay = new();
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private IReadOnlyList<CameraInfo> _cameras = [];
    private double _lastTick;
    private string _modelStatus = "";
    private int _modelGeneration;
    private double _lastLog;
    private readonly bool _firstRun;
    private bool _windowOpened;
    private bool _camerasEnumerated;
    private bool _startupChecked;

    public AppController(IClassicDesktopStyleApplicationLifetime lifetime)
    {
        bool hadFile = File.Exists(Settings.DefaultPath);
        _settings = Settings.Load();
        // First run: no settings yet, or settings from before devices were remembered.
        _firstRun = !hadFile ||
            (_settings.CameraName.Length == 0 && _settings.FeedbackScreen.Length == 0 && _settings.DimmedScreen.Length == 0);
        _engine = new MotionEngine(_settings);
        _worker = new PoseWorker(_engine, _settings);
        _camera.FrameArrived += _worker.Submit;

        Feedback = new FeedbackWindow();
        Feedback.View.ShowCamera = _settings.ShowCameraImage;
        Feedback.View.KeypointThreshold = _settings.Detection.KeypointScoreThreshold;
        WireUi();

        PlaceFeedback();
        Feedback.Opened += (_, _) =>
        {
            Feedback.WindowState = WindowState.Maximized;
            PlaceOverlay();
            _overlay.ShowOverlay();
            _windowOpened = true;
            CheckDevicesOnStartup();
            // After the check: if it opened the settings, the window stays up until they close.
            ApplyFeedbackPlace();
        };
        Feedback.Closed += async (_, _) =>
        {
            _timer?.Stop();
            _overlay.Close();
            await _camera.DisposeAsync();
            _worker.Dispose();
            lifetime.Shutdown();
        };
        Feedback.Screens.Changed += (_, _) =>
        {
            PlaceOverlay();
            ApplyFeedbackPlace();
            RefreshChoices();
        };

        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) => Tick());
        _timer.Start();

        RefreshChoices();
        _ = Task.Run(() =>
        {
            _cameras = CameraService.Enumerate();
            Dispatcher.UIThread.Post(() =>
            {
                _camerasEnumerated = true;
                RefreshChoices();
                _ = OpenCameraAsync();
                CheckDevicesOnStartup();
            });
        });
        _ = LoadModelAsync();
    }

    public FeedbackWindow Feedback { get; }

    // ---- Wiring ----------------------------------------------------------------------------

    private void WireUi()
    {
        Feedback.CameraChanged += name =>
        {
            _settings.CameraName = name;
            Save();
            _ = OpenCameraAsync();
        };
        Feedback.FeedbackScreenChanged += key =>
        {
            _settings.FeedbackScreen = key;
            Save();
            ApplyFeedbackPlace();
        };
        Feedback.DimmedScreenChanged += key =>
        {
            _settings.DimmedScreen = key;
            Save();
            PlaceOverlay();
            ApplyFeedbackPlace();
            RefreshChoices(); // the feedback can no longer go to the movie screen as "another screen"
        };
        Feedback.ModelChanged += id =>
        {
            _settings.Model = id;
            Save();
            _ = LoadModelAsync();
        };
        Feedback.MirrorChanged += v =>
        {
            _settings.Mirror = v;
            Save();
        };
        Feedback.ShowCameraChanged += v =>
        {
            _settings.ShowCameraImage = v;
            Feedback.View.ShowCamera = v;
            Save();
            RefreshOptions();
        };
        Feedback.ImageBrightnessChanged += v =>
        {
            _settings.CameraImageBrightness = Math.Round(v, 2);
            Save();
        };
        Feedback.PauseToggled += () =>
        {
            _engine.Paused = !_engine.Paused;
            Feedback.SetPaused(_engine.Paused);
        };
        Feedback.SettingsOpened += RefreshChoices;
        Feedback.SettingsClosed += () =>
        {
            SaveDevicesInUse();
            ApplyFeedbackPlace();
        };
    }

    private void Save()
    {
        try
        {
            _settings.Save();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Could not save settings: {e.Message}");
        }
    }

    // ---- Startup: first run and saved devices -------------------------------------------------

    /// <summary>
    /// Once the window is open and the cameras are known: on the very first start, or if the
    /// saved camera or screens are not connected any more, open the settings dialog and say why.
    /// Otherwise everything resumes as it was.
    /// </summary>
    private void CheckDevicesOnStartup()
    {
        if (_startupChecked || !_windowOpened || !_camerasEnumerated) return;
        _startupChecked = true;

        var problems = new List<string>();
        if (_firstRun)
        {
            problems.Add(ScreenList().Count > 1
                ? "Welcome! Please choose the camera, which screen to dim and where the feedback goes."
                : "Welcome! Please choose the camera. The movie plays on this screen; the feedback is hidden " +
                  "(or shown faintly in a corner). Restore this window from the taskbar to come back here.");
        }
        else
        {
            if (_cameras.Count == 0)
            {
                problems.Add("No camera found. Connect one and choose it here.");
            }
            else if (_settings.CameraName.Length > 0 && _cameras.All(c => c.Name != _settings.CameraName))
            {
                problems.Add($"The camera \"{_settings.CameraName}\" is not connected.");
            }

            var screens = ScreenList().Select(s => s.Key).ToHashSet();
            if (_settings.FeedbackScreen.Length > 0 && !_settings.FeedbackScreen.StartsWith('@') &&
                !screens.Contains(_settings.FeedbackScreen) && screens.Count > 1)
            {
                problems.Add($"The feedback screen \"{_settings.FeedbackScreen}\" is not connected.");
            }

            if (_settings.DimmedScreen.Length > 0 && !screens.Contains(_settings.DimmedScreen))
            {
                problems.Add($"The movie screen \"{_settings.DimmedScreen}\" is not connected.");
            }
        }

        if (problems.Count > 0) Feedback.OpenSettings(string.Join("\n", problems));
    }

    /// <summary>Remembers the devices actually in use (including fallbacks the user accepted).</summary>
    private void SaveDevicesInUse()
    {
        var camera = SelectedCamera();
        if (camera is not null) _settings.CameraName = camera.Name;
        string dimmed = KeyOf(ResolveScreen(_settings.DimmedScreen, preferSecondary: true));
        if (dimmed.Length > 0) _settings.DimmedScreen = dimmed;
        var (place, screen) = ResolveFeedback();
        _settings.FeedbackScreen = place switch
        {
            FeedbackPlace.MovieScreen => Settings.FeedbackOnMovieScreen,
            FeedbackPlace.Hidden => Settings.FeedbackHidden,
            _ => KeyOf(screen),
        };
        Save();
    }

    // ---- Feedback place: another screen, faint on the movie screen, or hidden -----------------

    private enum FeedbackPlace { Screen, MovieScreen, Hidden }

    /// <summary>
    /// Where the feedback goes. A saved screen that is the movie screen, or that is not
    /// connected while no other screen is free, means hidden: with a single screen the
    /// feedback is hidden unless chosen otherwise.
    /// </summary>
    private (FeedbackPlace Place, Screen? Screen) ResolveFeedback()
    {
        if (_settings.FeedbackScreen == Settings.FeedbackOnMovieScreen) return (FeedbackPlace.MovieScreen, null);
        if (_settings.FeedbackScreen == Settings.FeedbackHidden) return (FeedbackPlace.Hidden, null);
        var dimmed = ResolveScreen(_settings.DimmedScreen, preferSecondary: true);
        var others = ScreenList().Where(s => !SameScreen(s.Screen, dimmed)).ToList();
        if (others.Count == 0) return (FeedbackPlace.Hidden, null);
        var match = others.FirstOrDefault(s => s.Key == _settings.FeedbackScreen).Screen;
        return (FeedbackPlace.Screen, match ?? others.FirstOrDefault(s => s.Screen.IsPrimary).Screen ?? others[0].Screen);
    }

    private static bool SameScreen(Screen? a, Screen? b) => a is not null && b is not null && a.Bounds == b.Bounds;

    /// <summary>
    /// Shows the feedback where it belongs: maximized on its own screen, or, when it shares
    /// the movie screen or is hidden, with the control window minimized (restore it from the
    /// taskbar for the settings) and, on the movie screen, faintly in a corner of the overlay.
    /// </summary>
    private void ApplyFeedbackPlace()
    {
        var (place, _) = ResolveFeedback();
        _overlay.ShowFeedback(place == FeedbackPlace.MovieScreen ? _settings.FeedbackOnMovieScreenOpacity : null);
        PlaceFeedback();
        if (!_windowOpened || Feedback.SettingsOpen) return;
        if (place == FeedbackPlace.Screen)
        {
            if (Feedback.WindowState == WindowState.Minimized) Feedback.WindowState = WindowState.Maximized;
        }
        else
        {
            Feedback.WindowState = WindowState.Minimized;
        }
    }

    // ---- Screens -----------------------------------------------------------------------------

    private IReadOnlyList<(string Key, Screen Screen)> ScreenList()
    {
        var all = Feedback.Screens.All;
        var list = new List<(string, Screen)>();
        for (int i = 0; i < all.Count; i++)
        {
            string? name = all[i].DisplayName;
            bool unique = !string.IsNullOrWhiteSpace(name) && all.Count(s => s.DisplayName == name) == 1;
            list.Add((unique ? name! : $"#{i + 1}", all[i]));
        }

        return list;
    }

    private Screen? ResolveScreen(string key, bool preferSecondary)
    {
        var list = ScreenList();
        if (list.Count == 0) return null;
        var match = list.FirstOrDefault(s => s.Key == key).Screen;
        if (match is not null) return match;
        return preferSecondary
            ? list.FirstOrDefault(s => !s.Screen.IsPrimary).Screen ?? list[0].Screen
            : list.FirstOrDefault(s => s.Screen.IsPrimary).Screen ?? list[0].Screen;
    }

    private string KeyOf(Screen? screen) => ScreenList().FirstOrDefault(s => ReferenceEquals(s.Screen, screen) || s.Screen.Bounds == screen?.Bounds).Key ?? "";

    private void PlaceFeedback()
    {
        var screen = ResolveFeedback().Screen ?? ResolveScreen(_settings.DimmedScreen, preferSecondary: true);
        if (screen is null) return;
        bool wasMaximized = Feedback.WindowState is WindowState.Maximized or WindowState.FullScreen;
        if (wasMaximized) Feedback.WindowState = WindowState.Normal;
        var area = screen.WorkingArea;
        Feedback.Position = new Avalonia.PixelPoint(area.X + 40, area.Y + 40);
        if (wasMaximized) Feedback.WindowState = WindowState.Maximized;
    }

    private void PlaceOverlay()
    {
        var screen = ResolveScreen(_settings.DimmedScreen, preferSecondary: true);
        if (screen is not null) _overlay.PlaceOn(screen);
    }

    private void RefreshChoices()
    {
        var screens = ScreenList().Select(s => new Choice(s.Key,
            $"{s.Key} – {s.Screen.Bounds.Width}×{s.Screen.Bounds.Height}{(s.Screen.IsPrimary ? " (primary)" : "")}")).ToList();
        var cameras = _cameras.Select(c => new Choice(c.Name, c.Label)).ToList();
        if (cameras.Count == 0) cameras.Add(new Choice("", "No camera found"));
        var models = ModelCatalog.All.Select(m => new Choice(m.Id, m.Description)).ToList();

        var dimmed = ResolveScreen(_settings.DimmedScreen, true);
        var places = ScreenList().Where(s => !SameScreen(s.Screen, dimmed)).Select(s => new Choice(s.Key,
            $"On screen {s.Key} – {s.Screen.Bounds.Width}×{s.Screen.Bounds.Height}{(s.Screen.IsPrimary ? " (primary)" : "")}")).ToList();
        places.Add(new Choice(Settings.FeedbackOnMovieScreen, "On the movie screen – small and faint, in a corner"));
        places.Add(new Choice(Settings.FeedbackHidden, "Hidden"));
        var (place, feedbackScreen) = ResolveFeedback();
        string placeKey = place switch
        {
            FeedbackPlace.MovieScreen => Settings.FeedbackOnMovieScreen,
            FeedbackPlace.Hidden => Settings.FeedbackHidden,
            _ => KeyOf(feedbackScreen),
        };

        Feedback.SetChoices(new SettingsChoices(
            cameras, SelectedCamera()?.Name ?? "",
            screens, KeyOf(dimmed),
            places, placeKey,
            models, ModelCatalog.Find(_settings.Model).Id));
        RefreshOptions();
    }

    private void RefreshOptions() => Feedback.SetOptions(new SettingsOptions(
        _settings.Mirror, _settings.ShowCameraImage, _settings.CameraImageBrightness,
        $"Timings and detection thresholds: {Settings.DefaultPath} (restart after editing)"));

    // ---- Camera & model ----------------------------------------------------------------------

    private CameraInfo? SelectedCamera() =>
        _cameras.FirstOrDefault(c => c.Name == _settings.CameraName) ?? _cameras.FirstOrDefault();

    private async Task OpenCameraAsync()
    {
        var cam = SelectedCamera();
        if (cam is null) return;
        await Task.Run(() => _camera.OpenAsync(cam, _settings.CameraFps, _settings.DynamicFrameRate));
    }

    private async Task LoadModelAsync()
    {
        int generation = ++_modelGeneration;
        var model = ModelCatalog.Find(_settings.Model);
        try
        {
            _modelStatus = $"Loading {model.Id}…";
            var follower = await Task.Run(() =>
            {
                var finder = new RtmoEstimator(ModelCatalog.Resolve(model), intraOpThreads: 2);
                try
                {
                    return new PoseFollower(finder, new RtmPoseTracker(ModelCatalog.Resolve(ModelCatalog.RtmPoseT)));
                }
                catch
                {
                    finder.Dispose();
                    throw;
                }
            });
            if (generation != _modelGeneration)
            {
                follower.Dispose();
                return;
            }

            _worker.SetFollower(follower);
            _modelStatus = $"{model.Id} + {ModelCatalog.RtmPoseT.Id}";
        }
        catch (Exception e)
        {
            _modelStatus = $"Model error: {e.Message}";
        }
    }

    // ---- Frame loop --------------------------------------------------------------------------

    private void Tick()
    {
        double now = _clock.Elapsed.TotalSeconds;
        double dt = Math.Min(0.5, now - _lastTick);
        _lastTick = now;

        var snapshot = _engine.Tick(dt);
        if ((int)now != (int)(now - dt)) _overlay.KeepOnTop();
        _overlay.Update(snapshot, Feedback.SettingsOpen);

        var view = Feedback.View;
        view.Snapshot = snapshot;
        view.SetFrame(_worker.LatestDisplay);
        view.ShowStatus = Feedback.SettingsOpen;
        view.ImageBrightness = _settings.CameraImageBrightness;
        string overlayNote = _overlay.NativeStatus is null ? "" : $" · overlay: {_overlay.NativeStatus}";
        string error = _worker.LastError is null ? "" : $" · error: {_worker.LastError}";
        view.Status = $"{_camera.Status} (getting {_camera.ActualFps:F0}{(_camera.FrameRateNote.Length > 0 ? ", " + _camera.FrameRateNote : "")}) · {_modelStatus} · gamma {_worker.BrightnessGamma:F2} · {_worker.Fps:F0} fps (decode {_worker.Timing.DecodeMs:F0} ms, tracking {_worker.Timing.InferMs:F0} ms, finding {_worker.Timing.DetectMs:F0} ms) · people: {snapshot.People.Count}{overlayNote}{error}";
        view.InvalidateVisual();

        var corner = _overlay.CornerFeedback;
        if (corner.IsVisible)
        {
            corner.SetFrame(_worker.LatestDisplay);
            corner.ShowCamera = _settings.ShowCameraImage;
            corner.KeypointThreshold = _settings.Detection.KeypointScoreThreshold;
            corner.ImageBrightness = _settings.CameraImageBrightness;
        }

        if (Verbose && now - _lastLog > 2)
        {
            _lastLog = now;
            Console.WriteLine($"[{now:F0}s]{(snapshot.Paused ? " PAUSED ·" : "")} {view.Status} · slices: " +
                string.Join(" | ", snapshot.Slices.Select(s => $"{s.Slice.X0:F2}-{s.Slice.X1:F2} @ {s.Brightness:F2}")));
            foreach (var p in snapshot.People)
            {
                Console.WriteLine($"    person {p.SeatNumber} (track {p.TrackId}, {(p.SeenNow ? "seen" : "lost")}): credit {p.Credit:F0} s " +
                    $"({p.CreditFraction:P0} of the ring) · reps " +
                    string.Join(", ", p.Reps.Where(r => r.Value > 0).Select(r => $"{r.Key} {r.Value:0.#}")) +
                    $" · measurable: {string.Join(", ", p.Trackable)}");
            }
        }
    }

    /// <summary>Print the status line to the console every two seconds (command line: --verbose).</summary>
    public static bool Verbose { get; set; }
}
