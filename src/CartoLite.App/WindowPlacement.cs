using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace CartoLite.App;

internal static class WindowPlacement
{
    public static void FitOnStartup(Window window) => window.SourceInitialized += (_,_) =>
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (HwndSource.FromHwnd(handle)?.CompositionTarget is not { } target) return;

        const uint nearestMonitor = 2;
        var monitor = MonitorFromWindow(handle,nearestMonitor);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor,ref info) || !GetWindowRect(handle,out var bounds)) return;

        var fromPixels = target.TransformFromDevice;
        var work = new Rect(fromPixels.Transform(new Point(info.Work.Left,info.Work.Top)),
            fromPixels.Transform(new Point(info.Work.Right,info.Work.Bottom)));
        if (work.Width <= 0 || work.Height <= 0) return;

        // WPF window dimensions use device-independent units. The work area
        // excludes the taskbar and is reported in the window's monitor pixels.
        double width = Math.Min(window.Width,work.Width);
        double height = Math.Min(window.Height,work.Height);
        window.MinWidth = Math.Min(window.MinWidth,width);
        window.MinHeight = Math.Min(window.MinHeight,height);
        window.Width = width;
        window.Height = height;

        var center = fromPixels.Transform(new Point(
            (bounds.Left + bounds.Right) / 2.0,(bounds.Top + bounds.Bottom) / 2.0));
        window.Left = Math.Clamp(center.X-width/2,work.Left,Math.Max(work.Left,work.Right-width));
        window.Top = Math.Clamp(center.Y-height/2,work.Top,Math.Max(work.Top,work.Bottom-height));
    };

    [StructLayout(LayoutKind.Sequential)]
    struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo
    {
        public int Size;
        public NativeRect Bounds, Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    static extern nint MonitorFromWindow(nint window, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetWindowRect(nint window, out NativeRect rect);
}
