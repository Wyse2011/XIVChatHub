using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace XIVChatHub;

/// <summary>Flashes the game's taskbar button when something arrives while you're in another window.</summary>
public static class WindowFlash
{
    [StructLayout(LayoutKind.Sequential)]
    private struct FLASHWINFO
    {
        public uint cbSize;
        public IntPtr hwnd;
        public uint dwFlags;
        public uint uCount;
        public uint dwTimeout;
    }

    [DllImport("user32.dll")] private static extern bool FlashWindowEx(ref FLASHWINFO pwfi);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);

    /// <summary>Is this key or mouse button held right now (read straight from Windows)?</summary>
    public static bool IsDown(int virtualKey)
    {
        try { return (GetAsyncKeyState(virtualKey) & 0x8000) != 0; }
        catch { return false; }
    }

    public const int RightButton = 0x02, Control = 0x11;

    private const uint FLASHW_ALL = 3, FLASHW_TIMERNOFG = 12;

    /// <summary>Is the game the window you're using right now?</summary>
    public static bool GameIsForeground()
    {
        try
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out var pid);
            return pid == (uint)Environment.ProcessId;
        }
        catch
        {
            return true;
        }
    }

    /// <summary>Flashes until you come back to the game.</summary>
    public static void Flash()
    {
        try
        {
            if (GameIsForeground()) return;
            var hwnd = Process.GetCurrentProcess().MainWindowHandle;
            if (hwnd == IntPtr.Zero) return;
            var info = new FLASHWINFO
            {
                cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(),
                hwnd = hwnd,
                dwFlags = FLASHW_ALL | FLASHW_TIMERNOFG,
                uCount = uint.MaxValue,
                dwTimeout = 0,
            };
            FlashWindowEx(ref info);
        }
        catch (Exception ex)
        {
            Plugin.Log.Debug(ex, "Couldn't flash the taskbar");
        }
    }
}
