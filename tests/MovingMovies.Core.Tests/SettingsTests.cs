namespace MovingMovies.Core.Tests;

public class SettingsUpgradeTests
{
    [Fact]
    public void OldDefaultsMoveToNewOnesButEditedValuesStay()
    {
        var path = Path.Combine(Path.GetTempPath(), $"settings-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, """{ "Detection": { "ArmRaiseUp": 0.2, "ArmRaiseDown": -0.3 } }""");
            var s = Config.Settings.Load(path);
            Assert.Equal(0.5, s.Detection.ArmRaiseUp);
            Assert.Equal(-0.3, s.Detection.ArmRaiseDown);
            Assert.Equal(15, s.Brightness.MaxCreditSeconds);
            Assert.Equal(7, s.Brightness.CreditPerRepSeconds);
            Assert.Equal(6, s.SettingsVersion);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
