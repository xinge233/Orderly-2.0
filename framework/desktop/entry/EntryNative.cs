#nullable enable
// 归序 2.0 · 桌面入口使用的 Win32 窗口定位与图标句柄声明。
using System;
using System.Runtime.InteropServices;

namespace Orderly.Desktop;

sealed partial class Workbench
{
    // ───────────── Win32（仅窗口定位与图标句柄） ─────────────

    [StructLayout(LayoutKind.Sequential)]
    struct RECT
    {
        public int Left, Top, Right, Bottom;
        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, int flags);
    [DllImport("user32.dll")]
    static extern IntPtr MonitorFromRect(ref RECT lprc, uint dwFlags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", SetLastError = true)]
    static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool DestroyIcon(IntPtr hIcon);

    static RECT EntryMonitorWork(RECT r)
    {
        var fallback = new RECT { Left = 0, Top = 0, Right = 1024, Bottom = 768 };
        var h = MonitorFromRect(ref r, MONITOR_DEFAULTTONEAREST);
        if (h == IntPtr.Zero) return fallback;
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        return GetMonitorInfo(h, ref info) && info.rcWork.Width > 0 && info.rcWork.Height > 0 ? info.rcWork : fallback;
    }
}
