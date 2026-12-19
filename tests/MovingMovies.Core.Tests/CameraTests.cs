using MovingMovies.Core.Camera;
using MovingMovies.Core.Pose;

namespace MovingMovies.Core.Tests;

public class CameraTests
{
    // ---- Auto brightness --------------------------------------------------------------------

    [Fact]
    public void BrightFramesAreLeftAlone()
    {
        Assert.Equal(1, AutoBrightness.GammaFor(mean: 130, target: 110));
        Assert.Equal(1, AutoBrightness.GammaFor(mean: 50, target: 0)); // switched off
    }

    [Fact]
    public void DarkFramesAreBrightenedTowardsTheTarget()
    {
        double gamma = AutoBrightness.GammaFor(mean: 50, target: 110);
        Assert.InRange(gamma, AutoBrightness.MinGamma, 0.99);
        Assert.Equal(110, 255 * Math.Pow(50 / 255.0, gamma), 1);
    }

    [Fact]
    public void BrighteningIsBounded()
    {
        Assert.Equal(AutoBrightness.MinGamma, AutoBrightness.GammaFor(mean: 2, target: 110));
        Assert.Equal(AutoBrightness.MinGamma, AutoBrightness.GammaFor(mean: 0, target: 110));
    }

    [Fact]
    public void ProcessAdaptsGraduallyAndKeepsBlackAndWhite()
    {
        var auto = new AutoBrightness(110);
        var frame = new byte[300 * 3];
        Array.Fill(frame, (byte)30);
        frame[0] = 0;
        frame[3] = 255;

        var first = (byte[])frame.Clone();
        auto.Process(first);
        Assert.True(first[6] > 30, "the first frame is already a little brighter");
        Assert.True(first[6] < 100, "but it does not jump");

        for (int i = 0; i < 60; i++) auto.Process((byte[])frame.Clone());
        var settled = (byte[])frame.Clone();
        auto.Process(settled);
        Assert.InRange((int)settled[6], 90, 120);
        Assert.Equal(0, settled[0]);
        Assert.Equal(255, settled[3]);
    }

    [Fact]
    public void MeanLumaOfGreyFrame()
    {
        var frame = new byte[3000];
        Array.Fill(frame, (byte)77);
        Assert.Equal(77, AutoBrightness.MeanLuma(frame), 0);
    }

    // ---- Finding the devices of a camera -------------------------------------------------------

    [Fact]
    public void DevicesOfMatchesTheNamesInSysfs()
    {
        var root = Path.Combine(Path.GetTempPath(), $"v4l-{Guid.NewGuid():N}");
        try
        {
            void Device(string node, string name)
            {
                Directory.CreateDirectory(Path.Combine(root, "sys", node));
                File.WriteAllText(Path.Combine(root, "sys", node, "name"), name + "\n");
            }

            Device("video0", "Integrated Camera: Integrated C");
            Device("video1", "Integrated Camera: Integrated C");
            Device("video2", "USB Camera");
            Directory.CreateDirectory(Path.Combine(root, "dev"));

            var devices = LinuxCameraControls.DevicesOf(
                "Integrated Camera: Integrated C", Path.Combine(root, "sys"), Path.Combine(root, "dev"));
            Assert.Equal([Path.Combine(root, "dev", "video0"), Path.Combine(root, "dev", "video1")], devices);
            Assert.Empty(LinuxCameraControls.DevicesOf("", Path.Combine(root, "sys"), Path.Combine(root, "dev")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ControlsNeverThrowOnMissingDevices()
    {
        Assert.False(LinuxCameraControls.TrySet("/nonexistent/video9", LinuxCameraControls.DynamicFrameRate, 0));
        Assert.Null(LinuxCameraControls.TryGet("/nonexistent/video9", LinuxCameraControls.DynamicFrameRate));
        Assert.Null(V4L2Capture.TryStart("/nonexistent/video9", 640, 480, 15, 1, _ => { }, out var error));
        Assert.NotEmpty(error);
    }

    [Fact]
    public void FourCcOfMjpeg()
    {
        Assert.Equal(0x47504A4Du, V4L2Capture.Mjpeg);
    }
}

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
