using System.Runtime.InteropServices;
using System.Text;

namespace MovingMovies.Vision.Camera;

/// <summary>
/// Sets controls of a webcam on Linux (Video4Linux), which the capture library does not offer.
/// </summary>
/// <remarks>
/// <para>
/// Many webcams lower their frame rate in dim light to expose each frame longer (the control
/// "Exposure, Dynamic Framerate", <c>exposure_auto_priority</c>). In a dark living room with a
/// movie running, the laptop camera gave 8 instead of 30 frames a second, but with fixed 30 fps
/// the frames were nearly black. Moving Movies therefore keeps it on by default (setting
/// <c>DynamicFrameRate</c>); the sibling projects, used in lit rooms, switch it off.
/// </para>
/// <para>
/// Only on Linux. Nothing here throws: a camera without the control, a device which cannot be
/// opened or is no camera, a system without /sys or without libc, all leave the camera as it is.
/// Ported from the sibling projects (ski-lioness, auslender, …).
/// </para>
/// </remarks>
public static class LinuxCameraControls
{
    /// <summary>V4L2_CID_EXPOSURE_AUTO_PRIORITY: "Exposure, Dynamic Framerate".</summary>
    public const uint DynamicFrameRate = 0x009A0903;

    // _IOWR('V', 27/28, struct v4l2_control): struct v4l2_control is { __u32 id; __s32 value; }.
    private const ulong GetControl = 0xC008561B;
    private const ulong SetControl = 0xC008561C;

    // _IOR('V', 0, struct v4l2_capability), 104 bytes.
    private const ulong QueryCapability = 0x80685600;

    private const int ReadWrite = 0x2;
    private const int NonBlocking = 0x800;

    [StructLayout(LayoutKind.Sequential)]
    private struct Control
    {
        public uint Id;
        public int Value;
    }

    [DllImport("libc", EntryPoint = "open", SetLastError = true, CharSet = CharSet.Ansi, BestFitMapping = false)]
    private static extern int Open([MarshalAs(UnmanagedType.LPStr)] string path, int flags);

    [DllImport("libc", EntryPoint = "ioctl", SetLastError = true)]
    private static extern int Ioctl(int descriptor, ulong request, ref Control control);

    [DllImport("libc", EntryPoint = "ioctl", SetLastError = true)]
    private static extern int IoctlBuffer(int descriptor, ulong request, byte[] buffer);

    [DllImport("libc", EntryPoint = "close", SetLastError = true)]
    private static extern int Close(int descriptor);

    /// <summary>
    /// The video devices (e.g. "/dev/video0") of the camera with the given name. A camera
    /// often has two (the picture and its metadata).
    /// </summary>
    /// <remarks>
    /// A device matches if its name under <paramref name="sysRoot"/> is the camera's, or if the
    /// device itself reports it (the "card" of VIDIOC_QUERYCAP), in case a driver names them
    /// differently.
    /// </remarks>
    public static List<string> DevicesOf(
        string cameraName, string sysRoot = "/sys/class/video4linux", string devRoot = "/dev")
    {
        var devices = new SortedSet<string>(StringComparer.Ordinal);
        string wanted = cameraName.Trim();
        if (wanted.Length == 0) return [];

        foreach (string entry in ListSafely(() => Directory.GetDirectories(sysRoot)))
        {
            string? name = ReadSafely(Path.Combine(entry, "name"));
            if (name != null && name.Trim() == wanted) devices.Add(Path.Combine(devRoot, Path.GetFileName(entry)));
        }

        foreach (string device in ListSafely(() => Directory.GetFiles(devRoot, "video*")))
        {
            if (!devices.Contains(device) && CardOf(device)?.Trim() == wanted) devices.Add(device);
        }

        return [.. devices];
    }

    /// <summary>The name which a video device reports (its "card"), or null.</summary>
    public static string? CardOf(string device)
    {
        if (!OperatingSystem.IsLinux()) return null;
        return WithDevice(device, descriptor =>
        {
            // struct v4l2_capability: driver[16], card[32], bus_info[32], five __u32 (104 bytes).
            var capability = new byte[104];
            if (IoctlBuffer(descriptor, QueryCapability, capability) != 0) return null;
            int end = Array.IndexOf(capability, (byte)0, 16, 32);
            return Encoding.UTF8.GetString(capability, 16, (end < 0 ? 48 : end) - 16);
        });
    }

    /// <summary>
    /// Switches the dynamic frame rate of the camera with the given name on (the camera slows
    /// down in the dark to expose longer) or off (keeps the full frame rate). Returns the devices
    /// on which it was set. The camera keeps the value after the app closes, so set it explicitly.
    /// </summary>
    public static List<string> SetDynamicFrameRate(string cameraName, bool enabled)
    {
        var done = new List<string>();
        if (!OperatingSystem.IsLinux() || string.IsNullOrWhiteSpace(cameraName)) return done;
        foreach (string device in DevicesOf(cameraName))
        {
            if (TrySet(device, DynamicFrameRate, enabled ? 1 : 0)) done.Add(device);
        }

        return done;
    }

    /// <summary>Keeps the full frame rate (switches the dynamic frame rate off).</summary>
    public static List<string> KeepFullFrameRate(string cameraName) => SetDynamicFrameRate(cameraName, false);

    /// <summary>Sets a control of a video device; false if it could not.</summary>
    public static bool TrySet(string device, uint id, int value)
    {
        if (!OperatingSystem.IsLinux()) return false;
        return WithDevice(device, descriptor =>
        {
            var control = new Control { Id = id, Value = value };
            return Ioctl(descriptor, SetControl, ref control) == 0;
        });
    }

    /// <summary>Reads a control of a video device; null if it could not.</summary>
    public static int? TryGet(string device, uint id)
    {
        if (!OperatingSystem.IsLinux()) return null;
        return WithDevice<int?>(device, descriptor =>
        {
            var control = new Control { Id = id };
            return Ioctl(descriptor, GetControl, ref control) == 0 ? control.Value : null;
        });
    }

    private static T? WithDevice<T>(string device, Func<int, T?> action)
    {
        int descriptor = -1;
        try
        {
            descriptor = Open(device, ReadWrite | NonBlocking);
            return descriptor < 0 ? default : action(descriptor);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            return default;
        }
        finally
        {
            // Nothing to do if closing fails: we only read or set a control.
            if (descriptor >= 0) _ = Close(descriptor);
        }
    }

    private static string[] ListSafely(Func<string[]> list)
    {
        try
        {
            return list();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return [];
        }
    }

    private static string? ReadSafely(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
