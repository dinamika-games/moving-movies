using MovingMovies.Core.Brightness;
using MovingMovies.Core.Config;

namespace MovingMovies.Core.Tests;

public class BrightnessTests
{
    private static readonly BrightnessSettings S = new()
    {
        CreditPerRepSeconds = 20,
        MaxCreditSeconds = 180,
        StartCreditSeconds = 60,
        FadeOutSeconds = 90,
        FadeInSeconds = 1,
        MinBrightness = 0.05,
    };

    private static void Advance(BrightnessController c, double seconds, double dt = 0.1)
    {
        for (double t = 0; t < seconds - 1e-9; t += dt) c.Update(dt);
    }

    [Fact]
    public void StaysBrightWhileThereIsStartCredit()
    {
        var c = new BrightnessController(S);
        Advance(c, 59);
        Assert.Equal(1, c.Brightness, 3);
    }

    [Fact]
    public void FadesLinearlyToMinimumAfterCreditRunsOut()
    {
        var c = new BrightnessController(S);
        Advance(c, 60 + 45);
        Assert.InRange(c.Brightness, 0.50, 0.55); // half way: 1 - 0.5 * 0.95 = 0.525
        Advance(c, 60);
        Assert.Equal(0.05, c.Brightness, 3);
    }

    [Fact]
    public void RepRestoresFullBrightnessWithinFadeIn()
    {
        var c = new BrightnessController(S, startCredit: 0);
        Advance(c, 200);
        Assert.Equal(0.05, c.Brightness, 3);

        c.AddReps(1);
        Advance(c, 0.5);
        Assert.InRange(c.Brightness, 0.5, 0.6);
        Advance(c, 0.6);
        Assert.Equal(1, c.Brightness, 3);

        // One rep = 20 s of light (counted from the rep), then the fade starts again.
        Advance(c, 18);
        Assert.Equal(1, c.Brightness, 3);
        Advance(c, 10);
        Assert.True(c.Brightness < 1);
    }

    [Fact]
    public void CreditIsCapped()
    {
        var c = new BrightnessController(S, startCredit: 0);
        c.AddReps(100);
        Assert.Equal(180, c.Credit, 3);
    }

    [Fact]
    public void HalfRepsGiveHalfCredit()
    {
        var c = new BrightnessController(S, startCredit: 0);
        c.AddReps(0.5);
        Assert.Equal(10, c.Credit, 3);
    }
}
