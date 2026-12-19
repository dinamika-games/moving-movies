using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace MovingMovies.App.Platform;

/// <summary>
/// Makes the dimming overlay ignore the mouse (clicks reach the movie player underneath),
/// never take focus and, on macOS, stay visible above full-screen apps on every Space.
/// Best effort: failures are reported, not thrown.
/// </summary>
public static class OverlayNative
{
    /// <summary>
    /// Called before the window is shown for the first time. On X11 the window becomes
    /// override-redirect: the window manager leaves it alone and keeps it above everything,
    /// including full-screen video players (an "always on top" hint is not enough for that).
    /// </summary>
    public static string? Prepare(Window window)
    {
        if (!OperatingSystem.IsLinux()) return null;
        try
        {
            var handle = window.TryGetPlatformHandle();
            return handle is null ? "no native window handle" : X11.SetOverrideRedirect(handle.Handle);
        }
        catch (Exception e)
        {
            return e.Message;
        }
    }

    /// <summary>
    /// Keeps the overlay above windows that were raised later, and click-through also for
    /// child windows Avalonia may have created since (X11 only).
    /// </summary>
    public static void Raise(Window window, bool clickThrough)
    {
        if (!OperatingSystem.IsLinux()) return;
        try
        {
            var handle = window.TryGetPlatformHandle();
            if (handle is null) return;
            X11.Raise(handle.Handle);
            if (clickThrough) X11.Apply(handle.Handle);
        }
        catch
        {
            // Best effort.
        }
    }

    /// <summary>Called once the window is open: click-through and focus behaviour.</summary>
    public static string? Apply(Window window)
    {
        try
        {
            var handle = window.TryGetPlatformHandle();
            if (handle is null) return "no native window handle";
            if (OperatingSystem.IsWindows()) return Win32.Apply(handle.Handle);
            if (OperatingSystem.IsMacOS()) return Mac.Apply(handle.Handle, handle.HandleDescriptor);
            if (OperatingSystem.IsLinux()) return X11.Apply(handle.Handle);
            return "unsupported platform";
        }
        catch (Exception e)
        {
            return e.Message;
        }
    }

    private static class Win32
    {
        private const int GwlExStyle = -20;
        private const long WsExTransparent = 0x00000020;
        private const long WsExToolWindow = 0x00000080;
        private const long WsExLayered = 0x00080000;
        private const long WsExNoActivate = 0x08000000;

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
        private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        public static string? Apply(IntPtr hwnd)
        {
            long style = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
            style |= WsExTransparent | WsExLayered | WsExNoActivate | WsExToolWindow;
            SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(style));
            return null;
        }
    }

    private static class Mac
    {
        private const string ObjC = "/usr/lib/libobjc.A.dylib";

        [DllImport(ObjC)]
        private static extern IntPtr sel_registerName(string name);

        [DllImport(ObjC, EntryPoint = "objc_msgSend")]
        private static extern IntPtr SendPtr(IntPtr receiver, IntPtr selector);

        [DllImport(ObjC, EntryPoint = "objc_msgSend")]
        private static extern void SendBool(IntPtr receiver, IntPtr selector, [MarshalAs(UnmanagedType.I1)] bool value);

        [DllImport(ObjC, EntryPoint = "objc_msgSend")]
        private static extern void SendNInt(IntPtr receiver, IntPtr selector, nint value);

        [DllImport(ObjC, EntryPoint = "objc_msgSend")]
        private static extern void SendNUInt(IntPtr receiver, IntPtr selector, nuint value);

        private const nuint CanJoinAllSpaces = 1 << 0;
        private const nuint Stationary = 1 << 4;
        private const nuint IgnoresCycle = 1 << 6;
        private const nuint FullScreenAuxiliary = 1 << 8;
        private const nint ScreenSaverLevel = 1000;

        public static string? Apply(IntPtr handle, string? descriptor)
        {
            IntPtr window = handle;
            if (descriptor is not null && descriptor.Contains("NSView", StringComparison.OrdinalIgnoreCase))
            {
                window = SendPtr(handle, sel_registerName("window"));
            }

            if (window == IntPtr.Zero) return "no NSWindow";
            SendBool(window, sel_registerName("setIgnoresMouseEvents:"), true);
            SendBool(window, sel_registerName("setHasShadow:"), false);
            SendNUInt(window, sel_registerName("setCollectionBehavior:"), CanJoinAllSpaces | Stationary | IgnoresCycle | FullScreenAuxiliary);
            SendNInt(window, sel_registerName("setLevel:"), ScreenSaverLevel);
            return null;
        }
    }

    private static class X11
    {
        private const int ShapeInput = 2;
        private const int ShapeSet = 0;
        private const int Unsorted = 0;

        [DllImport("libX11.so.6")]
        private static extern IntPtr XOpenDisplay(IntPtr name);

        [DllImport("libX11.so.6")]
        private static extern int XCloseDisplay(IntPtr display);

        [DllImport("libX11.so.6")]
        private static extern int XFlush(IntPtr display);

        [DllImport("libX11.so.6")]
        private static extern int XRaiseWindow(IntPtr display, IntPtr window);

        [DllImport("libX11.so.6")]
        private static extern int XChangeWindowAttributes(IntPtr display, IntPtr window, nuint valueMask, ref XSetWindowAttributes attributes);

        private const nuint CWOverrideRedirect = 1 << 9;

        [StructLayout(LayoutKind.Sequential)]
        private struct XSetWindowAttributes
        {
            public nuint BackgroundPixmap;
            public nuint BackgroundPixel;
            public nuint BorderPixmap;
            public nuint BorderPixel;
            public int BitGravity;
            public int WinGravity;
            public int BackingStore;
            public nuint BackingPlanes;
            public nuint BackingPixel;
            public int SaveUnder;
            public nint EventMask;
            public nint DoNotPropagateMask;
            public int OverrideRedirect;
            public nuint Colormap;
            public nuint Cursor;
        }

        private static string? WithDisplay(Action<IntPtr> action)
        {
            var display = XOpenDisplay(IntPtr.Zero);
            if (display == IntPtr.Zero) return "cannot open X display";
            try
            {
                action(display);
                XFlush(display);
                return null;
            }
            finally
            {
                XCloseDisplay(display);
            }
        }

        public static string? SetOverrideRedirect(IntPtr window) => WithDisplay(d =>
        {
            var attrs = new XSetWindowAttributes { OverrideRedirect = 1 };
            XChangeWindowAttributes(d, window, CWOverrideRedirect, ref attrs);
        });

        public static void Raise(IntPtr window) => WithDisplay(d => XRaiseWindow(d, window));

        [DllImport("libXext.so.6")]
        private static extern void XShapeCombineRectangles(
            IntPtr display, IntPtr window, int destKind, int xOff, int yOff,
            IntPtr rectangles, int count, int op, int ordering);

        [DllImport("libX11.so.6")]
        private static extern int XQueryTree(
            IntPtr display, IntPtr window, out IntPtr root, out IntPtr parent, out IntPtr children, out uint count);

        [DllImport("libX11.so.6")]
        private static extern int XFree(IntPtr data);

        /// <summary>
        /// An empty input shape makes the window transparent for pointer input. Avalonia renders
        /// into a full-size child window, which catches clicks on its own (seen on XWayland),
        /// so every window below the top level gets the empty shape too.
        /// </summary>
        public static string? Apply(IntPtr window) => WithDisplay(d =>
        {
            foreach (var w in SelfAndDescendants(d, window))
            {
                XShapeCombineRectangles(d, w, ShapeInput, 0, 0, IntPtr.Zero, 0, ShapeSet, Unsorted);
            }
        });

        private static List<IntPtr> SelfAndDescendants(IntPtr display, IntPtr window)
        {
            var all = new List<IntPtr> { window };
            for (int i = 0; i < all.Count && all.Count < 64; i++)
            {
                if (XQueryTree(display, all[i], out _, out _, out var children, out uint count) == 0) continue;
                for (int c = 0; c < count; c++) all.Add(Marshal.ReadIntPtr(children, c * IntPtr.Size));
                if (children != IntPtr.Zero) XFree(children);
            }

            return all;
        }
    }
}
