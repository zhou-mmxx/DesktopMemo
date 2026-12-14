using System.Runtime.InteropServices;
using System.Windows.Interop;
using Screen = System.Windows.Forms.Screen;
using PixelPoint = System.Drawing.Point;
using Bounds = System.Drawing.Rectangle;

namespace DesktopMemo;

internal static class Desktop
{
    // The visible paper has an extra transparent margin for the layered edge and the shadow.
    internal const int FrameWidth = 20, FrameHeight = 26;
    internal const int MinWidth = 240, MinHeight = 124;
    private const int ExtendedStyle = -20, ToolWindow = 0x80, AppWindow = 0x40000;
    private const int NoActivate = 0x10, NoMove = 2, NoSize = 1, NoZOrder = 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        internal int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetStyle(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetStyle(nint hwnd, int index, int value);
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, int flags);
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint hwnd, out NativeRect area);
    [DllImport("user32.dll")]
    private static extern nint MonitorFromPoint(PixelPoint point, uint flags);
    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(nint monitor, int mode, out uint x, out uint y);
    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern nint GetShellWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint hwnd, System.Text.StringBuilder title, int capacity);

    internal static void Configure(nint hwnd)
    {
        // Keep cards out of Alt+Tab and the taskbar, without blocking keyboard focus.
        SetStyle(hwnd, ExtendedStyle, (GetStyle(hwnd, ExtendedStyle) | ToolWindow) & ~AppWindow);
    }

    internal static bool IsDesktopActive()
    {
        nint active = GetForegroundWindow();
        if (active == 0) return false;
        if (active == GetShellWindow()) return true;
        var name = new System.Text.StringBuilder(32);
        GetClassName(active, name, name.Capacity);
        return name.ToString() is "Progman" or "WorkerW";
    }

    internal static void Lower(nint hwnd) =>
        SetWindowPos(hwnd, 1 /* HWND_BOTTOM */, 0, 0, 0, 0, NoActivate | NoMove | NoSize);

    internal static void Raise(nint hwnd)
    {
        // Explorer raises its desktop over ordinary HWND_TOP windows on Win+D.
        // Move through the topmost band and back without activation in the same turn.
        const int flags = NoActivate | NoMove | NoSize;
        SetWindowPos(hwnd, -1 /* HWND_TOPMOST */, 0, 0, 0, 0, flags);
        SetWindowPos(hwnd, -2 /* HWND_NOTOPMOST */, 0, 0, 0, 0, flags);
    }

    internal static Bounds Pixels(nint hwnd)
    {
        GetWindowRect(hwnd, out var rect);
        return Bounds.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
    }

    internal static void Move(nint hwnd, Bounds rect) =>
        SetWindowPos(hwnd, 0, rect.Left, rect.Top, rect.Width, rect.Height, NoActivate | NoZOrder);

    private static double Scale(Screen screen)
    {
        var monitor = MonitorFromPoint(screen.Bounds.Location, 2);
        return GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 && dpi > 0 ? dpi / 96d : 1;
    }

    internal static void Remember(nint hwnd, Memo memo)
    {
        var screen = Screen.FromHandle(hwnd);
        var rect = Pixels(hwnd);
        double scale = Scale(screen);
        if (rect.Width < 1 || rect.Height < 1 || rect.X <= -32000 || rect.Y <= -32000) return;
        memo.Monitor = screen.DeviceName;
        memo.X = (rect.Left - screen.WorkingArea.Left) / scale;
        memo.Y = (rect.Top - screen.WorkingArea.Top) / scale;
        memo.Width = Math.Max(MinWidth, rect.Width / scale - FrameWidth);
        memo.Height = Math.Max(MinHeight, rect.Height / scale - FrameHeight);
    }

    internal static Bounds Fit(Memo memo, Bounds work, double scale)
    {
        int width = Math.Clamp((int)Math.Round((Math.Max(MinWidth, memo.Width) + FrameWidth) * scale), 1, work.Width);
        int height = Math.Clamp((int)Math.Round((Math.Max(MinHeight, memo.Height) + FrameHeight) * scale), 1, work.Height);
        int x = work.Left + Math.Clamp((int)Math.Round(memo.X * scale), 0, work.Width - width);
        int y = work.Top + Math.Clamp((int)Math.Round(memo.Y * scale), 0, work.Height - height);
        return new Bounds(x, y, width, height);
    }

    internal static void Restore(nint hwnd, Memo memo)
    {
        var screen = Screen.AllScreens.FirstOrDefault(s => s.DeviceName == memo.Monitor) ?? Screen.PrimaryScreen!;
        Move(hwnd, Fit(memo, screen.WorkingArea, Scale(screen)));
        Remember(hwnd, memo);
    }

    internal static void ChooseSpot(Memo memo, IEnumerable<Memo> existing)
    {
        var screen = Screen.PrimaryScreen!;
        double scale = Scale(screen);
        memo.Monitor = screen.DeviceName;
        var occupied = existing.Where(m => m.Monitor == memo.Monitor && !m.Hidden && m.Deleted == null)
            .Select(m => new Rect(m.X, m.Y, m.Width + FrameWidth, m.Height + FrameHeight)).ToList();
        double rightX = Math.Max(0, screen.WorkingArea.Width / scale - 408);
        double maxY = Math.Max(0, screen.WorkingArea.Height / scale - 184);
        for (double x = rightX; x >= 0; x -= 392)
        {
            for (double y = Math.Min(28, maxY); y <= maxY; y += 196)
            {
                var area = new Rect(x, y, 380, 184);
                if (occupied.Any(r => r.IntersectsWith(area))) continue;
                memo.X = x;
                memo.Y = y;
                return;
            }
        }
        memo.X = Math.Max(0, rightX - 36 * (occupied.Count % 8 + 1));
        memo.Y = Math.Min(maxY, 36 * (occupied.Count % 8 + 1));
    }
}
