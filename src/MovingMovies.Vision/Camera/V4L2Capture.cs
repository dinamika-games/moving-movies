using System.Runtime.InteropServices;

namespace MovingMovies.Vision.Camera;

/// <summary>
/// Minimal Video4Linux2 capture of MJPEG frames, used on Linux instead of FlashCap because it
/// can choose the frame rate. FlashCap sets the format when the stream starts, which resets
/// the frame interval to the driver default (30 fps for most webcams). In a dark room a lower
/// rate (e.g. 15 fps) gives each frame twice the exposure.
/// </summary>
/// <remarks>
/// <para>
/// Same order as Godot's Linux camera feed (modules/camera/camera_feed_linux.cpp):
/// VIDIOC_S_FMT, then VIDIOC_S_PARM (the frame interval), then memory-mapped buffers and
/// VIDIOC_STREAMON. The interval must be set after the format, because setting the format
/// resets it, and before streaming, because the driver refuses it while streaming.
/// </para>
/// <para>
/// The structure layouts are those of 64-bit Linux (x86_64, arm64).
/// </para>
/// </remarks>
public sealed class V4L2Capture : IDisposable
{
    public static readonly uint Mjpeg = FourCc('M', 'J', 'P', 'G');

    // ioctl numbers for 64-bit Linux: _IOWR('V', nr, struct …).
    private const ulong VidiocSetFormat = 0xC0D05605;          // struct v4l2_format, 208 bytes
    private const ulong VidiocRequestBuffers = 0xC0145608;     // struct v4l2_requestbuffers, 20 bytes
    private const ulong VidiocQueryBuffer = 0xC0585609;        // struct v4l2_buffer, 88 bytes
    private const ulong VidiocQueueBuffer = 0xC058560F;
    private const ulong VidiocDequeueBuffer = 0xC0585611;
    private const ulong VidiocStreamOn = 0x40045612;           // int
    private const ulong VidiocStreamOff = 0x40045613;
    private const ulong VidiocGetParameters = 0xC0CC5615;      // struct v4l2_streamparm, 204 bytes
    private const ulong VidiocSetParameters = 0xC0CC5616;

    private const uint VideoCapture = 1;
    private const uint MemoryMmap = 1;
    private const int ReadWrite = 0x2;
    private const int NonBlocking = 0x800;
    private const int ProtRead = 0x1;
    private const int MapShared = 0x1;
    private const short PollIn = 0x1;
    private const int EAgain = 11;
    private const int EIntr = 4;
    private const uint BufferCount = 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct PollFd
    {
        public int Fd;
        public short Events;
        public short Revents;
    }

    [DllImport("libc", EntryPoint = "open", SetLastError = true, CharSet = CharSet.Ansi, BestFitMapping = false)]
    private static extern int Open([MarshalAs(UnmanagedType.LPStr)] string path, int flags);

    [DllImport("libc", EntryPoint = "close", SetLastError = true)]
    private static extern int Close(int fd);

    [DllImport("libc", EntryPoint = "ioctl", SetLastError = true)]
    private static extern int Ioctl(int fd, ulong request, byte[] argument);

    [DllImport("libc", EntryPoint = "ioctl", SetLastError = true)]
    private static extern int Ioctl(int fd, ulong request, ref int argument);

    [DllImport("libc", EntryPoint = "mmap", SetLastError = true)]
    private static extern IntPtr Mmap(IntPtr address, nuint length, int protection, int flags, int fd, nint offset);

    [DllImport("libc", EntryPoint = "munmap", SetLastError = true)]
    private static extern int Munmap(IntPtr address, nuint length);

    [DllImport("libc", EntryPoint = "poll", SetLastError = true)]
    private static extern int Poll(ref PollFd fds, nuint count, int timeoutMs);

    private readonly int _fd;
    private readonly IntPtr[] _buffers;
    private readonly uint[] _lengths;
    private readonly Action<byte[]> _onFrame;
    private readonly Thread _thread;
    private volatile bool _stop;

    private V4L2Capture(int fd, IntPtr[] buffers, uint[] lengths, double fps, Action<byte[]> onFrame)
    {
        _fd = fd;
        _buffers = buffers;
        _lengths = lengths;
        _onFrame = onFrame;
        FramesPerSecond = fps;
        _thread = new Thread(Run) { IsBackground = true, Name = "v4l2-capture" };
        _thread.Start();
    }

    /// <summary>The frame rate the driver accepted.</summary>
    public double FramesPerSecond { get; }

    public static uint FourCc(char a, char b, char c, char d) => a | ((uint)b << 8) | ((uint)c << 16) | ((uint)d << 24);

    /// <summary>
    /// Opens the device and starts streaming MJPEG at the given size and frame rate
    /// (frames per second = <paramref name="fpsNumerator"/> / <paramref name="fpsDenominator"/>).
    /// Returns null and an error message if anything fails; the device is then left closed.
    /// </summary>
    public static V4L2Capture? TryStart(
        string device, int width, int height, uint fpsNumerator, uint fpsDenominator,
        Action<byte[]> onFrame, out string error)
    {
        error = "";
        if (!OperatingSystem.IsLinux() || !(Environment.Is64BitProcess))
        {
            error = "V4L2 capture needs 64-bit Linux";
            return null;
        }

        int fd = -1;
        var mapped = new List<(IntPtr Address, uint Length)>();
        try
        {
            fd = Open(device, ReadWrite | NonBlocking);
            if (fd < 0) return Fail($"cannot open {device}", out error);

            // VIDIOC_S_FMT: type at 0, struct v4l2_pix_format at 8 (the union is 8-aligned).
            var format = new byte[208];
            Write(format, 0, VideoCapture);
            Write(format, 8, (uint)width);
            Write(format, 12, (uint)height);
            Write(format, 16, Mjpeg);
            Write(format, 20, 0); // V4L2_FIELD_ANY
            if (Ioctl(fd, VidiocSetFormat, format) != 0) return Fail("VIDIOC_S_FMT", out error);
            if (Read(format, 16) != Mjpeg) return Fail("camera refused MJPEG", out error);

            // VIDIOC_S_PARM: time per frame = 1 / fps. Best effort: keep going if refused.
            var parameters = new byte[204];
            Write(parameters, 0, VideoCapture);
            Write(parameters, 12, fpsDenominator);
            Write(parameters, 16, fpsNumerator);
            _ = Ioctl(fd, VidiocSetParameters, parameters);
            Array.Clear(parameters);
            Write(parameters, 0, VideoCapture);
            double fps = 0;
            if (Ioctl(fd, VidiocGetParameters, parameters) == 0 && Read(parameters, 12) != 0)
            {
                fps = (double)Read(parameters, 16) / Read(parameters, 12);
            }

            // VIDIOC_REQBUFS: count, type, memory.
            var request = new byte[20];
            Write(request, 0, BufferCount);
            Write(request, 4, VideoCapture);
            Write(request, 8, MemoryMmap);
            if (Ioctl(fd, VidiocRequestBuffers, request) != 0) return Fail("VIDIOC_REQBUFS", out error);
            uint count = Read(request, 0);
            if (count == 0) return Fail("no buffers", out error);

            var buffers = new IntPtr[count];
            var lengths = new uint[count];
            for (uint i = 0; i < count; i++)
            {
                var buffer = NewBuffer(i);
                if (Ioctl(fd, VidiocQueryBuffer, buffer) != 0) return Fail("VIDIOC_QUERYBUF", out error);
                uint offset = Read(buffer, 64);
                uint length = Read(buffer, 72);
                var address = Mmap(IntPtr.Zero, length, ProtRead, MapShared, fd, (nint)offset);
                if (address == new IntPtr(-1)) return Fail("mmap", out error);
                mapped.Add((address, length));
                buffers[i] = address;
                lengths[i] = length;
                if (Ioctl(fd, VidiocQueueBuffer, buffer) != 0) return Fail("VIDIOC_QBUF", out error);
            }

            int type = (int)VideoCapture;
            if (Ioctl(fd, VidiocStreamOn, ref type) != 0) return Fail("VIDIOC_STREAMON", out error);

            var capture = new V4L2Capture(fd, buffers, lengths, fps, onFrame);
            fd = -1; // owned by the capture now
            mapped.Clear();
            return capture;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            return Fail(e.Message, out error);
        }
        finally
        {
            foreach (var (address, length) in mapped) _ = Munmap(address, length);
            if (fd >= 0) _ = Close(fd);
        }
    }

    private static V4L2Capture? Fail(string what, out string error)
    {
        error = $"{what} failed (errno {Marshal.GetLastPInvokeError()})";
        return null;
    }

    private void Run()
    {
        var poll = new PollFd { Fd = _fd, Events = PollIn };
        while (!_stop)
        {
            poll.Revents = 0;
            int ready = Poll(ref poll, 1, 200);
            if (_stop) break;
            if (ready <= 0) continue;

            var buffer = NewBuffer(0);
            if (Ioctl(_fd, VidiocDequeueBuffer, buffer) != 0)
            {
                int errno = Marshal.GetLastPInvokeError();
                if (errno is EAgain or EIntr) continue;
                Thread.Sleep(50); // e.g. the camera was unplugged; Dispose ends the loop
                continue;
            }

            uint index = Read(buffer, 0);
            uint used = Read(buffer, 8);
            if (index < _buffers.Length && used > 0 && used <= _lengths[index])
            {
                var frame = new byte[used];
                Marshal.Copy(_buffers[index], frame, 0, (int)used);
                try
                {
                    _onFrame(frame);
                }
                catch
                {
                    // A consumer error must not kill the capture thread.
                }
            }

            _ = Ioctl(_fd, VidiocQueueBuffer, buffer);
        }
    }

    private static byte[] NewBuffer(uint index)
    {
        // struct v4l2_buffer (88 bytes): index 0, type 4, bytesused 8, …, memory 60, m.offset 64, length 72.
        var buffer = new byte[88];
        Write(buffer, 0, index);
        Write(buffer, 4, VideoCapture);
        Write(buffer, 60, MemoryMmap);
        return buffer;
    }

    private static void Write(byte[] b, int offset, uint value) => BitConverter.TryWriteBytes(b.AsSpan(offset), value);

    private static uint Read(byte[] b, int offset) => BitConverter.ToUInt32(b, offset);

    public void Dispose()
    {
        if (_stop) return;
        _stop = true;
        _thread.Join(1000);
        int type = (int)VideoCapture;
        _ = Ioctl(_fd, VidiocStreamOff, ref type);
        for (int i = 0; i < _buffers.Length; i++) _ = Munmap(_buffers[i], _lengths[i]);
        _ = Close(_fd);
    }
}
