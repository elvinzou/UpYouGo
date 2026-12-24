using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

internal sealed class WindowsFullscreenSource : IFullscreenSource
{
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Rect Monitor, Work; public int Flags; }
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr window);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, int flags);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(Point point, int flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder name, int count);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out Rect rect, int size);
    private readonly uint processId = (uint)Process.GetCurrentProcess().Id;

    public bool IsFullscreenAt(int x, int y)
    {
        IntPtr window = GetForegroundWindow();
        if (window == IntPtr.Zero || window == GetShellWindow() || IsIconic(window)) return false;
        uint owner; GetWindowThreadProcessId(window, out owner);
        if (owner == processId) return false;
        var name = new StringBuilder(256); GetClassName(window, name, name.Capacity);
        if (name.ToString() == "WorkerW" || name.ToString() == "Progman" || name.ToString().StartsWith("Shell_")) return false;
        IntPtr monitor = MonitorFromPoint(new Point { X = x, Y = y }, 2);
        if (monitor != MonitorFromWindow(window, 2)) return false;
        // Maximized captioned windows are ordinary work, including auto-hidden taskbars.
        if (IsZoomed(window) && (GetWindowLong(window, -16) & 0x00C00000) != 0) return false;
        var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
        Rect bounds;
        if (!GetMonitorInfo(monitor, ref info) || !GetWindowRect(window, out bounds)) return false;
        Rect frame;
        if (DwmGetWindowAttribute(window, 9, out frame, Marshal.SizeOf(typeof(Rect))) == 0) bounds = frame;
        if (!Covers(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom,
            info.Monitor.Left, info.Monitor.Top, info.Monitor.Right, info.Monitor.Bottom)) return false;
        string processName = "";
        try { using (var process = Process.GetProcessById((int)owner)) processName = process.ProcessName; }
        catch (ArgumentException) { return false; } // Foreground window closed during the probe.
        catch (InvalidOperationException) { return false; }
        catch (System.ComponentModel.Win32Exception) { } // Keep detecting protected fullscreen apps.
        return !IsCaptureOverlay(processName, name.ToString(), GetWindowLong(window, -20));
    }

    // A capture selector can cover the monitor just like a game. Match the host
    // AND its tool-window identity, so Weixin video windows still enter quiet mode.
    internal static bool IsCaptureOverlay(string processName, string className, int extendedStyle)
    {
        if (string.Equals(processName, "ScreenClippingHost", StringComparison.OrdinalIgnoreCase)
            || string.Equals(processName, "SnippingTool", StringComparison.OrdinalIgnoreCase)) return true;
        bool chat = string.Equals(processName, "Weixin", StringComparison.OrdinalIgnoreCase)
            || string.Equals(processName, "WeChat", StringComparison.OrdinalIgnoreCase)
            || string.Equals(processName, "QQ", StringComparison.OrdinalIgnoreCase);
        if (!chat) return false;
        return string.Equals(className, "ScreenCaptureWnd", StringComparison.OrdinalIgnoreCase)
            || string.Equals(className, "WeChatCaptureWnd", StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrEmpty(className) && className.StartsWith("Qt", StringComparison.Ordinal)
                && ((extendedStyle & 0x00000080) != 0 || className.Contains("QWindowTool")));
    }

    internal static bool Covers(int l, int t, int r, int b, int ml, int mt, int mr, int mb)
    {
        return Math.Abs(l - ml) <= 2 && Math.Abs(t - mt) <= 2 && Math.Abs(r - mr) <= 2 && Math.Abs(b - mb) <= 2;
    }
}
