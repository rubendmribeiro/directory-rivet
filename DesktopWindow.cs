using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace DirectoryRivet;

internal static class DesktopWindow
{
    private const int CornerRadiusDip = 10;
    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint window, out WindowRect rectangle);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern nint CreateRectRgn(int left, int top, int right, int bottom);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern nint CreateRoundRectRgn(int left, int top, int right, int bottom, int ellipseWidth, int ellipseHeight);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EqualRgn(nint left, nint right);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetDpiForWindow(nint window);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsZoomed(nint window);

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmSetWindowAttribute(nint window, uint attribute, ref uint value, uint size);

    [DllImport("gdi32.dll", ExactSpelling = true)]
    private static extern int DeleteObject(nint handle);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetWindowRgn(nint window, nint region);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int SetWindowRgn(nint window, nint region, [MarshalAs(UnmanagedType.Bool)] bool redraw);

    internal static void RoundMainWindow(Window window, Border frame)
    {
        if (HwndSource.FromHwnd(new WindowInteropHelper(window).Handle) is not { } source) return;
        const int windowPositionChanged = 0x0047, dpiChanged = 0x02E0;
        var applying = false;
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            const uint borderColor = 34;
            uint noBorder = 0xFFFFFFFE;
            DwmSetWindowAttribute(source.Handle, borderColor, ref noBorder, sizeof(uint));
        }
        source.AddHook((nint handle, int message, nint wParam, nint lParam, ref bool handled) =>
        {
            if (message == windowPositionChanged) Apply();
            if (message == dpiChanged) window.Dispatcher.InvokeAsync(Apply);
            return 0;
        });
        Apply();

        void Apply()
        {
            if (source.IsDisposed) return;
            var handle = source.Handle;
            if (applying || handle == 0) return;
            var maximized = IsZoomed(handle);
            frame.CornerRadius = new CornerRadius(maximized ? 0 : CornerRadiusDip);
            // WindowChrome keeps the maximized region aligned with the monitor work area.
            if (maximized || !GetWindowRect(handle, out var area)) return;
            var width = area.Right - area.Left;
            var height = area.Bottom - area.Top;
            if (width <= 0 || height <= 0) return;
            var diameter = Math.Max(1, (int)Math.Round(2 * CornerRadiusDip * (GetDpiForWindow(handle) / 96d)));
            var rounded = CreateRoundRectRgn(0, 0, width + 1, height + 1, diameter, diameter);
            var current = CreateRectRgn(0, 0, 0, 0);
            if (rounded == 0) { if (current != 0) DeleteObject(current); return; }
            applying = true;
            try
            {
                if (current != 0 && GetWindowRgn(handle, current) != 0 && EqualRgn(current, rounded)) return;
                if (SetWindowRgn(handle, rounded, true) != 0) rounded = 0;
            }
            finally
            {
                applying = false;
                if (rounded != 0) DeleteObject(rounded);
                if (current != 0) DeleteObject(current);
            }
        }
    }

    internal static bool AlignWithOwner(Window window, Window owner)
    {
        const uint noZOrderOrActivation = 0x0004 | 0x0010;
        var target = new WindowInteropHelper(window).Handle;
        var source = new WindowInteropHelper(owner).Handle;
        if (target == 0 || source == 0 || !GetWindowRect(source, out var area)) return false;
        SetWindowPos(target, 0, area.Left, area.Top, area.Right - area.Left, area.Bottom - area.Top, noZOrderOrActivation);

        var region = CreateRectRgn(0, 0, 0, 0);
        if (region == 0) return false;
        if (GetWindowRgn(source, region) != 0 && SetWindowRgn(target, region, true) != 0)
            return true; // Windows owns the region after SetWindowRgn succeeds.
        DeleteObject(region);
        SetWindowRgn(target, 0, true);
        return false;
    }

    internal static void ClipSurface(FrameworkElement surface, Window window)
    {
        while (window is FormWindow overlay && overlay.Owner is { } owner)
            window = owner;
        var radius = window.WindowState == WindowState.Maximized ? 0 : CornerRadiusDip;
        if (surface is Border border) border.CornerRadius = new CornerRadius(radius);
        if (radius == 0 || surface.ActualWidth <= 0 || surface.ActualHeight <= 0)
        {
            surface.Clip = null;
            return;
        }
        surface.Clip = new RectangleGeometry(new Rect(0, 0, surface.ActualWidth, surface.ActualHeight), radius, radius);
    }
}
