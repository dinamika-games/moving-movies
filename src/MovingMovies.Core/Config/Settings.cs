using System.Text.Json;
using System.Text.Json.Serialization;

namespace MovingMovies.Core.Config;

public sealed class Settings
{
    // ---- Devices -------------------------------------------------------------------------
    /// <summary>Camera device name as reported by the OS. Empty = first camera.</summary>
    public string CameraName { get; set; } = "";

    /// <summary>Display name of the screen that shows the feedback window. Empty = primary.</summary>
    public string FeedbackScreen { get; set; } = "";

    /// <summary><see cref="FeedbackScreen"/>: the feedback is drawn faintly in a corner of the movie screen.</summary>
    public const string FeedbackOnMovieScreen = "@movie-screen";

    /// <summary><see cref="FeedbackScreen"/>: no feedback is shown (the control window stays minimized).</summary>
    public const string FeedbackHidden = "@hidden";

    /// <summary>Opacity of the feedback drawn on the movie screen: faint, so it does not distract.</summary>
    public double FeedbackOnMovieScreenOpacity { get; set; } = 0.2;

    /// <summary>Display name of the screen to dim (the movie screen). Empty = first non-primary.</summary>
    public string DimmedScreen { get; set; } = "";

    /// <summary>Model id from the model catalog (MovingMovies.Vision.Pose.ModelCatalog).</summary>
    public string Model { get; set; } = "rtmo-t";

    /// <summary>
    /// Mirror the camera image so that the person sitting on the left (seen from the sofa)
    /// gets the left part of the movie screen. Correct when camera and screen face the viewers.
    /// </summary>
    public bool Mirror { get; set; } = true;

    /// <summary>
    /// Camera frame rate to ask for. With <see cref="DynamicFrameRate"/> on, this is the rate in
    /// good light; in the dark the camera goes slower to expose longer.
    /// </summary>
    public double CameraFps { get; set; } = 30;

    /// <summary>
    /// Let the camera lower its frame rate in the dark to expose each frame longer (the V4L2
    /// control "Exposure, Dynamic Framerate"; Linux only). A dark living room then gives ~8 fps
    /// of usable pictures instead of 30 fps of nearly black ones.
    /// </summary>
    public bool DynamicFrameRate { get; set; } = true;

    /// <summary>
    /// Brighten dark frames (gamma) before pose estimation and display, aiming at this mean
    /// brightness (0–255). 0 switches it off.
    /// </summary>
    public double AutoBrightnessTarget { get; set; } = 110;

    // ---- Feedback screen -----------------------------------------------------------------
    public bool ShowCameraImage { get; set; } = true;

    /// <summary>Brightness of the (grayscale) camera image on the feedback screen, 0..1.</summary>
    public double CameraImageBrightness { get; set; } = 0.15;

    // ---- Brightness logic ----------------------------------------------------------------
    public BrightnessSettings Brightness { get; set; } = new();

    // ---- Detection -----------------------------------------------------------------------
    public DetectionSettings Detection { get; set; } = new();

    // ---- Persistence ---------------------------------------------------------------------
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static string AppDataDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MovingMovies");

    public static string DefaultPath => Path.Combine(AppDataDir, "settings.json");

    public static Settings Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (File.Exists(path))
            {
                var settings = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), JsonOptions) ?? new Settings();
                settings.Upgrade();
                return settings;
            }
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            Console.Error.WriteLine($"Could not read settings from {path}: {e.Message}. Using defaults.");
        }

        return new Settings { SettingsVersion = CurrentVersion };
    }

    /// <summary>Version of the defaults this file was written with; see <see cref="Upgrade"/>.</summary>
    /// A file from before versions has none and reads as 1; new settings are current.
    public int SettingsVersion { get; set; } = 1;

    private const int CurrentVersion = 6;

    /// <summary>
    /// Settings files hold every value, so changed defaults would never reach existing users.
    /// Values still at an old default move to the new one; values the user edited stay.
    /// </summary>
    internal void Upgrade()
    {
        if (SettingsVersion < 2)
        {
            // Version 2: arm raises also count pull-ups (hands back at shoulder height).
            if (Detection.ArmRaiseUp == 0.2) Detection.ArmRaiseUp = 0.5;
            if (Detection.ArmRaiseDown == -0.4) Detection.ArmRaiseDown = 0.2;
        }

        if (SettingsVersion < 3)
        {
            // Version 3: breaks of at most ~20 s; the ring loses a segment every 2 s.
            if (Brightness.CreditPerRepSeconds == 20) Brightness.CreditPerRepSeconds = 8;
            if (Brightness.MaxCreditSeconds == 180) Brightness.MaxCreditSeconds = 24;
            if (Brightness.StartCreditSeconds == 60) Brightness.StartCreditSeconds = 24;
            if (Brightness.FadeOutSeconds == 90) Brightness.FadeOutSeconds = 6;
        }

        if (SettingsVersion < 4)
        {
            // Version 4: a full bank lasts 15 s (dark ~20 s after the last movement).
            if (Brightness.CreditPerRepSeconds == 8) Brightness.CreditPerRepSeconds = 5;
            if (Brightness.MaxCreditSeconds == 24) Brightness.MaxCreditSeconds = 15;
            if (Brightness.StartCreditSeconds == 24) Brightness.StartCreditSeconds = 15;
        }

        if (SettingsVersion < 5)
        {
            // Version 5: charging is a bit faster than discharging.
            if (Brightness.CreditPerRepSeconds == 5) Brightness.CreditPerRepSeconds = 7;
        }

        if (SettingsVersion < 6)
        {
            // Version 6: sitting still must not count as head turns.
            // (0.15 and 0.05 were defaults during development.)
            if (Detection.HeadTurnOut is 0.12 or 0.15) Detection.HeadTurnOut = 0.22;
            if (Detection.HeadTurnBack is 0.04 or 0.05) Detection.HeadTurnBack = 0.08;
        }

        SettingsVersion = CurrentVersion;
    }

    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, JsonOptions));
    }
}

public sealed class BrightnessSettings
{
    /// <summary>Seconds of full brightness earned per repetition.</summary>
    /// One repetition fills almost half the ring: moving steadily (a repetition every ~3 s)
    /// fills it in ~10 s, a bit faster than the 15 s it takes to empty.
    public double CreditPerRepSeconds { get; set; } = 7;

    /// <summary>
    /// Upper bound for banked credit: the longest break before the slice starts to dim. With
    /// the fade-out the movie is dark about 20 s after the last movement.
    /// </summary>
    public double MaxCreditSeconds { get; set; } = 15;

    /// <summary>Credit a newly detected person starts with (a full ring).</summary>
    public double StartCreditSeconds { get; set; } = 15;

    /// <summary>Time to fade from full brightness to <see cref="MinBrightness"/> once credit runs out.</summary>
    public double FadeOutSeconds { get; set; } = 6;

    /// <summary>Time to come back from dark to full brightness after a repetition.</summary>
    public double FadeInSeconds { get; set; } = 1;

    /// <summary>Lowest brightness of a slice, 0..1.</summary>
    public double MinBrightness { get; set; } = 0.05;

    /// <summary>A person who is not seen any more keeps their slice for this long.</summary>
    public double LostPersonTimeoutSeconds { get; set; } = 30;
}

public sealed class DetectionSettings
{
    public float PersonScoreThreshold { get; set; } = 0.35f;
    public float KeypointScoreThreshold { get; set; } = 0.3f;

    /// <summary>Frames a new person must be seen before getting a slice (filters ghosts).</summary>
    public int ConfirmFrames { get; set; } = 5;

    /// <summary>
    /// A detection with fewer visible keypoints, or from which no exercise can be measured,
    /// is ignored as if nobody were there.
    /// </summary>
    public int MinVisibleKeypoints { get; set; } = 5;

    // 1€ filter on keypoints, in units of the frame height (see Pose.OneEuroFilter).
    /// <summary>Cutoff in Hz at rest: lower = smoother but laggier when sitting still.</summary>
    public double SmoothingMinCutoff { get; set; } = 1.0;

    /// <summary>How fast the cutoff rises with speed (per frame height per second): higher = less lag.</summary>
    public double SmoothingBeta { get; set; } = 5.0;

    /// <summary>Cutoff in Hz for the speed estimate.</summary>
    public double SmoothingDerivativeCutoff { get; set; } = 1.0;

    // Arm stretch (inside → out): wrist distance / shoulder width.
    public double ArmStretchClosed { get; set; } = 1.3;
    public double ArmStretchOpen { get; set; } = 2.3;

    // Arm raise / pull-up: (shoulder.y − wrist.y) / torso length. Up = hands overhead,
    // down = hands back at about shoulder height (a pull-up) or lower.
    public double ArmRaiseUp { get; set; } = 0.5;
    public double ArmRaiseDown { get; set; } = 0.2;

    // Arm lift from the elbow: elbow height above its resting (lowest recent) height / torso
    // length. Up = a quarter torso lifted, down = back within a tenth.
    public double ElbowLiftUp { get; set; } = 0.25;
    public double ElbowLiftDown { get; set; } = 0.1;

    // Wing flap / lateral raise: 1 − (elbow.y − shoulder.y) / upper-arm length; 0 = hanging,
    // 1 = at shoulder height. Up = elbow within a quarter upper arm below the shoulder.
    public double WingFlapUp { get; set; } = 0.75;
    public double WingFlapDown { get; set; } = 0.35;

    // Head left/right: sideways nose offset from the shoulders' middle / shoulder width, or
    // half the slope of the eye line (tilt), whichever is larger, vs. resting. Out = a clear
    // turn or a tilt of about 25°; the small sways of sitting still stay below it.
    public double HeadTurnOut { get; set; } = 0.22;

    // Crunch / sit-up: shoulder drop below upright (torso lengths), or 1 − shoulder–hip height /
    // its upright value, whichever is larger. Curled = a quarter torso down, upright = within a tenth.
    public double CrunchCurled { get; set; } = 0.25;
    public double CrunchUpright { get; set; } = 0.1;
    public double HeadTurnBack { get; set; } = 0.08;

    // Knee raise: knee lift above its resting height / torso length.
    public double KneeRaiseUp { get; set; } = 0.25;
    public double KneeRaiseDown { get; set; } = 0.1;

    // Knee lift on its own: knee height above its resting (lowest recent) height / torso length.
    public double KneeLiftUp { get; set; } = 0.2;
    public double KneeLiftDown { get; set; } = 0.08;

    // Leg stretch: ankle lift relative to knee (vs. resting) / torso length.
    public double LegStretchUp { get; set; } = 0.35;
    public double LegStretchDown { get; set; } = 0.15;
}
