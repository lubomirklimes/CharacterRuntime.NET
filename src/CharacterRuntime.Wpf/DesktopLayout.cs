using System.Runtime.InteropServices;
using System.Windows;

namespace CharacterRuntime.Wpf;

/// <summary>One monitor in desktop logical units (see <see cref="DesktopLayout"/>).</summary>
/// <param name="Bounds">The monitor rectangle.</param>
/// <param name="WorkArea">The monitor rectangle without the taskbar and docked bars (balloons are kept inside it).</param>
/// <param name="Scale">The monitor's display scale (effective DPI ÷ 96).</param>
public sealed record DesktopMonitor(Rect Bounds, Rect WorkArea, double Scale, bool IsPrimary);

/// <summary>
/// The desktop coordinate contract of <see cref="DesktopStage"/>. Desktop logical units are <b>virtual-screen physical pixels divided by the
/// primary monitor's scale</b>: one linear space over every monitor (so movement stays a straight line at a constant speed across monitors
/// with different scale factors), equal to WPF DIPs on the primary monitor, with negative coordinates for monitors left of or above the
/// primary one. A character keeps the same physical size on every monitor. The conversion is pure arithmetic and can be tested with
/// simulated monitor configurations; <see cref="Current"/> reads the real one.
/// </summary>
public sealed class DesktopLayout
{
    public DesktopLayout(double primaryScale, IReadOnlyList<DesktopMonitor> monitors)
    {
        if (!double.IsFinite(primaryScale) || primaryScale <= 0) throw new ArgumentOutOfRangeException(nameof(primaryScale));
        PrimaryScale = primaryScale; Monitors = monitors.Count > 0 ? monitors : [new(new(0, 0, 1920, 1080), new(0, 0, 1920, 1040), 1, true)];
        var v = Rect.Empty; foreach (var m in Monitors) v.Union(m.Bounds); VirtualBounds = v;
    }

    /// <summary>A layout from monitor rectangles in physical pixels (as Windows reports them to a per-monitor DPI aware process).</summary>
    public static DesktopLayout FromPhysical(IEnumerable<(Int32Rect Bounds, Int32Rect WorkArea, double Scale, bool IsPrimary)> monitors)
    {
        var list = monitors.ToList();
        double primary = list.FirstOrDefault(m => m.IsPrimary).Scale is > 0 and var s ? s : 1;
        static Rect R(Int32Rect r, double k) => new(r.X / k, r.Y / k, r.Width / k, r.Height / k);
        return new(primary, list.Select(m => new DesktopMonitor(R(m.Bounds, primary), R(m.WorkArea, primary), m.Scale, m.IsPrimary)).ToArray());
    }

    public double PrimaryScale { get; }
    public IReadOnlyList<DesktopMonitor> Monitors { get; }
    /// <summary>The union of all monitors (may start at negative coordinates).</summary>
    public Rect VirtualBounds { get; }
    public DesktopMonitor Primary => Monitors.FirstOrDefault(m => m.IsPrimary) ?? Monitors[0];

    public Point ToPhysical(Point logical) => new(logical.X * PrimaryScale, logical.Y * PrimaryScale);
    public Point FromPhysical(Point physical) => new(physical.X / PrimaryScale, physical.Y / PrimaryScale);
    /// <summary>The physical pixel rectangle of a logical rectangle (outward rounding).</summary>
    public Int32Rect ToPhysical(Rect logical)
    {
        int x = (int)Math.Floor(logical.X * PrimaryScale), y = (int)Math.Floor(logical.Y * PrimaryScale);
        return new(x, y, Math.Max(1, (int)Math.Ceiling(logical.Right * PrimaryScale) - x), Math.Max(1, (int)Math.Ceiling(logical.Bottom * PrimaryScale) - y));
    }
    /// <summary>The scale a window on a monitor of scale <paramref name="windowScale"/> applies to logical content so that it has the
    /// physical size of the primary-scale space (1 on the primary monitor and whenever all monitors share one scale).</summary>
    public double ContentScale(double windowScale) => windowScale > 0 ? PrimaryScale / windowScale : 1;
    /// <summary>The monitor containing <paramref name="logical"/>, else the nearest one.</summary>
    public DesktopMonitor MonitorAt(Point logical)
    {
        foreach (var m in Monitors) if (m.Bounds.Contains(logical)) return m;
        static double Distance(Rect r, Point p) { double dx = Math.Max(0, Math.Max(r.Left - p.X, p.X - r.Right)), dy = Math.Max(0, Math.Max(r.Top - p.Y, p.Y - r.Bottom)); return dx * dx + dy * dy; }
        return Monitors.MinBy(m => Distance(m.Bounds, logical))!;
    }

    /// <summary>The current monitors (Win32). Physical coordinates require a per-monitor DPI aware process (PerMonitorV2 manifest);
    /// otherwise Windows virtualizes them to the system scale, which keeps the contract consistent on a single scale.</summary>
    public static DesktopLayout Current()
    {
        var list = new List<(Int32Rect, Int32Rect, double, bool)>();
        Native.MonitorEnum callback = (IntPtr monitor, IntPtr dc, ref Native.RECT r, IntPtr data) =>
        {
            var info = new Native.MONITORINFO { cbSize = Marshal.SizeOf<Native.MONITORINFO>() };
            if (!Native.GetMonitorInfo(monitor, ref info)) return true;
            double scale = 1;
            try { if (Native.GetDpiForMonitor(monitor, 0, out uint dx, out _) == 0 && dx > 0) scale = dx / 96.0; } catch (DllNotFoundException) { } catch (EntryPointNotFoundException) { }
            list.Add((info.rcMonitor.ToInt32Rect(), info.rcWork.ToInt32Rect(), scale, (info.dwFlags & 1) != 0));
            return true;
        };
        Native.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
        GC.KeepAlive(callback);
        return FromPhysical(list);
    }
}

static class Native
{
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; public Int32Rect ToInt32Rect() => new(Left, Top, Right - Left, Bottom - Top); }
    [StructLayout(LayoutKind.Sequential)] public struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
    public delegate bool MonitorEnum(IntPtr monitor, IntPtr dc, ref RECT rect, IntPtr data);
    [DllImport("user32.dll")] public static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorEnum callback, IntPtr data);
    [DllImport("user32.dll")] public static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
    [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] public static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] public static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
    public static readonly IntPtr HwndTopmost = new(-1);
    public const int GwlExStyle = -20;
    public const long WsExToolWindow = 0x80, WsExNoActivate = 0x08000000, WsExAppWindow = 0x40000;
    public const uint SwpNoActivate = 0x10, SwpNoOwnerZOrder = 0x200;
}
