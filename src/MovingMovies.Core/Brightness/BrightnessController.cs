using MovingMovies.Core.Config;

namespace MovingMovies.Core.Brightness;

/// <summary>
/// Credit-based brightness for one slice of the movie screen. Repetitions bank seconds of
/// full brightness; when the bank is empty the slice fades linearly to the minimum. The next
/// repetition brings it back to full brightness within <see cref="BrightnessSettings.FadeInSeconds"/>.
/// </summary>
public sealed class BrightnessController
{
    private readonly BrightnessSettings _s;
    private double _dimElapsed;

    public BrightnessController(BrightnessSettings settings, double? startCredit = null)
    {
        _s = settings;
        Credit = Math.Min(startCredit ?? settings.StartCreditSeconds, settings.MaxCreditSeconds);
        Brightness = 1;
    }

    /// <summary>Banked seconds of full brightness.</summary>
    public double Credit { get; private set; }

    /// <summary>Current brightness, from <see cref="BrightnessSettings.MinBrightness"/> to 1.</summary>
    public double Brightness { get; private set; }

    /// <summary>The brightness we are heading to (1 while there is credit).</summary>
    public double Target => Credit > 0 ? 1 : FadedLevel();

    public void AddReps(double reps)
    {
        if (reps <= 0) return;
        Credit = Math.Min(_s.MaxCreditSeconds, Credit + reps * _s.CreditPerRepSeconds);
        _dimElapsed = 0;
    }

    public void Update(double dt)
    {
        if (dt <= 0) return;

        if (Credit > 0)
        {
            Credit = Math.Max(0, Credit - dt);
            _dimElapsed = 0;
        }
        else
        {
            _dimElapsed += dt;
        }

        double target = Target;
        if (target > Brightness)
        {
            double rate = _s.FadeInSeconds <= 0 ? double.PositiveInfinity : 1.0 / _s.FadeInSeconds;
            Brightness = Math.Min(target, Brightness + rate * dt);
        }
        else
        {
            // Never jump downwards: follow the linear fade (it is already gradual).
            Brightness = target;
        }
    }

    private double FadedLevel()
    {
        double min = Math.Clamp(_s.MinBrightness, 0, 1);
        if (_s.FadeOutSeconds <= 0) return min;
        double t = Math.Clamp(_dimElapsed / _s.FadeOutSeconds, 0, 1);
        return 1 - t * (1 - min);
    }
}
