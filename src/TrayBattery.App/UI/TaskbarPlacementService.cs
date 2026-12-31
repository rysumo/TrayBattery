using System.Runtime.InteropServices;
using System.Windows;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace TrayBattery.App.UI;

public readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Math.Max(0, Right - Left);
    public int Height => Math.Max(0, Bottom - Top);
    public bool IsEmpty => Width <= 0 || Height <= 0;
}

public readonly record struct TaskbarEnvironmentSnapshot(
    PixelRect TaskbarRect,
    PixelRect TrayNotifyRect,
    PixelRect MonitorRect,
    double DpiScale,
    bool IsTaskbarVisible,
    bool IsFullscreenActive);

public readonly record struct TaskbarPlacementResult(
    bool ShouldShow,
    double LeftDip,
    double TopDip);

public static class TaskbarPlacementCalculator
{
    private const double GapFromTrayDip = 8.0;
    private const double MinLeftMarginDip = 56.0;
    private const double FallbackTrayWidthDip = 310.0;

    public static TaskbarPlacementResult Calculate(
        TaskbarEnvironmentSnapshot env,
        int activeDeviceCount,
        double stripWidthDip,
        double stripHeightDip)
    {
        if (activeDeviceCount <= 0 ||
            !env.IsTaskbarVisible ||
            env.IsFullscreenActive ||
            env.TaskbarRect.IsEmpty ||
            stripWidthDip <= 0 ||
            stripHeightDip <= 0)
        {
            return new TaskbarPlacementResult(false, 0, 0);
        }

        double scale = env.DpiScale > 0 && !double.IsNaN(env.DpiScale) && !double.IsInfinity(env.DpiScale)
            ? env.DpiScale
            : 1.0;

        // Detect taskbar auto-hide slid off-screen (rect height <= 4px or outside monitor bounds).
        if (env.TaskbarRect.Height <= (int)Math.Ceiling(4 * scale) ||
            env.TaskbarRect.Width <= (int)Math.Ceiling(4 * scale))
        {
            return new TaskbarPlacementResult(false, 0, 0);
        }

        if (!env.MonitorRect.IsEmpty &&
            (env.TaskbarRect.Top >= env.MonitorRect.Bottom - 2 ||
             env.TaskbarRect.Bottom <= env.MonitorRect.Top + 2))
        {
            return new TaskbarPlacementResult(false, 0, 0);
        }

        double stripWidthPx = stripWidthDip * scale;
        double stripHeightPx = stripHeightDip * scale;
        double gapPx = GapFromTrayDip * scale;

        bool isHorizontalTaskbar = env.TaskbarRect.Width >= env.TaskbarRect.Height;
        double targetLeftPx;
        double targetTopPx;

        if (isHorizontalTaskbar)
        {
            double trayLeftPx = !env.TrayNotifyRect.IsEmpty &&
                                env.TrayNotifyRect.Left > env.TaskbarRect.Left &&
                                env.TrayNotifyRect.Left <= env.TaskbarRect.Right
                ? env.TrayNotifyRect.Left
                : env.TaskbarRect.Right - (FallbackTrayWidthDip * scale);

            double minLeftPx = env.TaskbarRect.Left + (MinLeftMarginDip * scale);
            double maxLeftPx = Math.Max(minLeftPx, env.TaskbarRect.Right - stripWidthPx - gapPx);

            targetLeftPx = Math.Clamp(trayLeftPx - stripWidthPx - gapPx, minLeftPx, maxLeftPx);
            targetTopPx = env.TaskbarRect.Top + ((env.TaskbarRect.Height - stripHeightPx) / 2.0);
        }
        else
        {
            // Vertical taskbar fallback: anchor cleanly near top of notification area.
            double trayTopPx = !env.TrayNotifyRect.IsEmpty &&
                               env.TrayNotifyRect.Top > env.TaskbarRect.Top &&
                               env.TrayNotifyRect.Top <= env.TaskbarRect.Bottom
                ? env.TrayNotifyRect.Top
                : env.TaskbarRect.Bottom - (120.0 * scale);

            targetLeftPx = env.TaskbarRect.Left + ((env.TaskbarRect.Width - stripWidthPx) / 2.0);
            targetTopPx = Math.Max(env.TaskbarRect.Top + gapPx, trayTopPx - stripHeightPx - gapPx);
        }

        return new TaskbarPlacementResult(true, targetLeftPx / scale, targetTopPx / scale);
    }
}

public static partial class Win32TaskbarProbe
{
    private const uint MonitorDefaultToNearest = 0x00000002;
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;
    private const int DwmwaCloaked = 14;
    private const uint GwHwndPrev = 3;

    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;
    private static readonly nint HwndTopMost = new(-1);

    public static void ApplyNonActivatingToolWindowStyle(nint hwnd)
    {
        if (hwnd == nint.Zero)
        {
            return;
        }

        nint exStyle = GetWindowLongPtr(hwnd, GwlExStyle);
        nint updated = exStyle | (nint)(WsExToolWindow | WsExNoActivate);
        if (updated != exStyle)
        {
            _ = SetWindowLongPtr(hwnd, GwlExStyle, updated);
        }
    }

    public static void AssertTopMostNoActivate(nint hwnd)
    {
        if (hwnd == nint.Zero)
        {
            return;
        }

        _ = SetWindowPos(hwnd, HwndTopMost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    public static TaskbarEnvironmentSnapshot CaptureEnvironment(double fallbackDpiScale, nint ownHwnd = 0)
    {
        nint shellTrayHwnd = FindWindowW("Shell_TrayWnd", null);
        if (shellTrayHwnd == nint.Zero)
        {
            return BuildFallbackSnapshot(fallbackDpiScale);
        }

        bool isVisible = IsWindowVisible(shellTrayHwnd);
        if (!GetWindowRect(shellTrayHwnd, out NativeRect rawTaskbarRect))
        {
            return BuildFallbackSnapshot(fallbackDpiScale);
        }

        PixelRect taskbarRect = ToPixelRect(rawTaskbarRect);
        if (taskbarRect.IsEmpty)
        {
            return BuildFallbackSnapshot(fallbackDpiScale);
        }

        PixelRect trayNotifyRect = default;
        nint trayNotifyHwnd = FindWindowExW(shellTrayHwnd, nint.Zero, "TrayNotifyWnd", null);
        if (trayNotifyHwnd != nint.Zero && GetWindowRect(trayNotifyHwnd, out NativeRect rawTrayRect))
        {
            trayNotifyRect = ToPixelRect(rawTrayRect);
        }

        PixelRect monitorRect = taskbarRect;
        nint taskbarMonitor = MonitorFromWindow(shellTrayHwnd, MonitorDefaultToNearest);
        if (taskbarMonitor != nint.Zero)
        {
            MonitorInfo info = new() { cbSize = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfoW(taskbarMonitor, ref info))
            {
                monitorRect = ToPixelRect(info.rcMonitor);
            }
        }

        double dpiScale = fallbackDpiScale;
        uint dpi = GetDpiForWindow(shellTrayHwnd);
        if (dpi >= 96)
        {
            dpiScale = dpi / 96.0;
        }

        bool isFullscreen = IsFullscreenBlockingTaskbar(shellTrayHwnd, ownHwnd, taskbarMonitor, monitorRect);
        return new TaskbarEnvironmentSnapshot(
            taskbarRect,
            trayNotifyRect,
            monitorRect,
            dpiScale,
            isVisible,
            isFullscreen);
    }

    private static TaskbarEnvironmentSnapshot BuildFallbackSnapshot(double fallbackDpiScale)
    {
        Forms.Screen? screen = Forms.Screen.PrimaryScreen;
        if (screen is null)
        {
            return new TaskbarEnvironmentSnapshot(default, default, default, fallbackDpiScale, false, false);
        }

        Drawing.Rectangle bounds = screen.Bounds;
        Drawing.Rectangle work = screen.WorkingArea;
        double scale = fallbackDpiScale > 0 ? fallbackDpiScale : 1.0;

        PixelRect monitorRect = new(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
        int taskbarTop = work.Bottom < bounds.Bottom ? work.Bottom : bounds.Bottom - (int)Math.Round(48 * scale);
        PixelRect taskbarRect = new(bounds.Left, taskbarTop, bounds.Right, bounds.Bottom);

        return new TaskbarEnvironmentSnapshot(
            taskbarRect,
            default,
            monitorRect,
            scale,
            IsTaskbarVisible: work.Bottom < bounds.Bottom,
            IsFullscreenActive: false);
    }

    private static bool IsFullscreenBlockingTaskbar(
        nint shellTrayHwnd,
        nint ownHwnd,
        nint taskbarMonitor,
        PixelRect monitorRect)
    {
        if (monitorRect.IsEmpty)
        {
            return false;
        }

        nint fgHwnd = GetForegroundWindow();
        if (fgHwnd == nint.Zero ||
            fgHwnd == shellTrayHwnd ||
            (ownHwnd != nint.Zero && fgHwnd == ownHwnd) ||
            !IsWindowVisible(fgHwnd) ||
            IsIconic(fgHwnd))
        {
            return false;
        }

        // Ignore cloaked UWP background windows (e.g. TextInputHost / Settings background hosts).
        if (DwmGetWindowAttribute(fgHwnd, DwmwaCloaked, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
        {
            return false;
        }

        // Ignore desktop / shell windows so clicking wallpaper or taskbar never hides the strip.
        string? className = GetWindowClassName(fgHwnd);
        if (className is "Progman"
            or "WorkerW"
            or "Shell_TrayWnd"
            or "Shell_SecondaryTrayWnd"
            or "NotifyIconOverflowWindow"
            or "TopLevelWindowForOverflowXamlIsland"
            or "ForegroundStaging"
            or "Windows.UI.Core.CoreWindow")
        {
            return false;
        }

        // Only hide if the foreground window is actually on the taskbar's monitor.
        if (taskbarMonitor != nint.Zero)
        {
            nint fgMonitor = MonitorFromWindow(fgHwnd, MonitorDefaultToNearest);
            if (fgMonitor != nint.Zero && fgMonitor != taskbarMonitor)
            {
                return false;
            }
        }

        if (!GetWindowRect(fgHwnd, out NativeRect rawFg))
        {
            return false;
        }

        PixelRect fgRect = ToPixelRect(rawFg);
        if (!IsRectCoveringMonitor(fgRect, monitorRect))
        {
            return false;
        }

        // Only treat as fullscreen-occluding if the foreground window is actually ABOVE Shell_TrayWnd in Z-order.
        // Apps like borderless Roblox often report 0,0->1920,1080 while the Windows 11 taskbar remains on top.
        return IsWindowAbove(fgHwnd, shellTrayHwnd);
    }

    public static bool IsWindowAbove(nint candidateAbove, nint referenceBelow)
    {
        if (candidateAbove == nint.Zero || referenceBelow == nint.Zero || candidateAbove == referenceBelow)
        {
            return false;
        }

        nint cursor = GetWindow(referenceBelow, GwHwndPrev);
        int guard = 0;
        while (cursor != nint.Zero && guard++ < 2048)
        {
            if (cursor == candidateAbove)
            {
                return true;
            }

            cursor = GetWindow(cursor, GwHwndPrev);
        }

        return false;
    }

    public static bool IsRectCoveringMonitor(PixelRect foregroundRect, PixelRect monitorRect)
    {
        if (foregroundRect.IsEmpty || monitorRect.IsEmpty)
        {
            return false;
        }

        return foregroundRect.Left <= monitorRect.Left &&
               foregroundRect.Top <= monitorRect.Top &&
               foregroundRect.Right >= monitorRect.Right &&
               foregroundRect.Bottom >= monitorRect.Bottom;
    }

    private static unsafe string? GetWindowClassName(nint hwnd)
    {
        char* buffer = stackalloc char[128];
        int len = GetClassNameW(hwnd, buffer, 128);
        return len > 0 ? new string(buffer, 0, len) : null;
    }

    private static PixelRect ToPixelRect(NativeRect r) => new(r.Left, r.Top, r.Right, r.Bottom);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int cbSize;
        public NativeRect rcMonitor;
        public NativeRect rcWork;
        public uint dwFlags;
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindowW(string? lpClassName, string? lpWindowName);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindWindowExW(nint hwndParent, nint hwndChildAfter, string? lpszClass, string? lpszWindow);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(nint hWnd, out NativeRect lpRect);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(nint hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(nint hWnd);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmGetWindowAttribute(
        nint hwnd,
        int dwAttribute,
        out int pvAttribute,
        int cbAttribute);

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static partial nint GetWindow(nint hWnd, uint uCmd);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial int GetClassNameW(nint hWnd, char* lpClassName, int nMaxCount);

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromWindow(nint hwnd, uint dwFlags);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfoW(nint hMonitor, ref MonitorInfo lpmi);

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint hwnd);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static partial nint GetWindowLongPtr(nint hWnd, int nIndex);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static partial nint SetWindowLongPtr(nint hWnd, int nIndex, nint dwNewLong);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(
        nint hWnd,
        nint hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint uFlags);
}
