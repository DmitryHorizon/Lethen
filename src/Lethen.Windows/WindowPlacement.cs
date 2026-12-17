using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Lethen.Core;

namespace Lethen.Windows;

public static class WindowPlacement
{
    private const uint MonitorDefaultToNearest = 2;
    private const uint NoZOrder = 0x0004, NoActivate = 0x0010;

    public static bool Restore(Window window,SavedWindowPlacement? saved)
    {
        if(saved is not {IsValid:true})return false;
        window.WindowStartupLocation=WindowStartupLocation.Manual;
        nint hwnd=new WindowInteropHelper(window).EnsureHandle();
        nint monitor=0;
        EnumDisplayMonitors(0,0,(candidate,_,_,_)=>
        {
            if(!TryGetMonitor(candidate,out var info)||!string.Equals(info.Device,saved.Display,StringComparison.OrdinalIgnoreCase))return true;
            monitor=candidate;
            return false;
        },0);
        bool connected=monitor!=0;
        if(!connected)monitor=MonitorFromWindow(GetForegroundWindow(),MonitorDefaultToNearest);
        if(!TryGetMonitor(monitor,out var target))return false;

        SetWindowPos(hwnd,0,target.Work.Left,target.Work.Top,0,0,NoZOrder|NoActivate|0x0001);
        double scale=ScaleFor(hwnd);
        var work=ToRect(target.Work);
        var bounds=CalculateRestoredBounds(work,saved,scale,connected);
        // Prefer a visible window on very small work areas, including after a DPI change.
        window.MinWidth=Math.Min(window.MinWidth,work.Width/scale);
        window.MinHeight=Math.Min(window.MinHeight,work.Height/scale);
        window.Width=bounds.Width/scale;
        window.Height=bounds.Height/scale;
        SetWindowPos(hwnd,0,(int)bounds.X,(int)bounds.Y,(int)bounds.Width,(int)bounds.Height,NoZOrder|NoActivate);
        if(saved.Maximized)window.WindowState=WindowState.Maximized;
        return true;
    }

    public static Rect CalculateRestoredBounds(Rect work,SavedWindowPlacement saved,double scale,bool connected)
    {
        double width=Math.Clamp(Math.Round(saved.Width*scale),1,work.Width);
        double height=Math.Clamp(Math.Round(saved.Height*scale),1,work.Height);
        double left=connected?work.Left+saved.Left*scale:work.Left+(work.Width-width)/2;
        double top=connected?work.Top+saved.Top*scale:work.Top+(work.Height-height)/2;
        return new(Math.Round(Math.Clamp(left,work.Left,work.Right-width)),Math.Round(Math.Clamp(top,work.Top,work.Bottom-height)),width,height);
    }

    public static SavedWindowPlacement? ReadNormalPlacement(Window window)
    {
        if(!window.IsVisible||window.WindowState!=WindowState.Normal)return null;
        nint hwnd=new WindowInteropHelper(window).Handle;
        // Native resize messages can arrive before WPF changes WindowState.
        if(hwnd==0||IsZoomed(hwnd)||IsIconic(hwnd)||!GetWindowRect(hwnd,out var bounds)||!TryGetMonitor(MonitorFromWindow(hwnd,MonitorDefaultToNearest),out var monitor))return null;
        double scale=ScaleFor(hwnd);
        return new(monitor.Device,(bounds.Left-monitor.Work.Left)/scale,(bounds.Top-monitor.Work.Top)/scale,
            (bounds.Right-bounds.Left)/scale,(bounds.Bottom-bounds.Top)/scale,false);
    }

    public static bool HasMaximizedSize(Window window)
    {
        nint hwnd=new WindowInteropHelper(window).Handle;
        if(hwnd==0||!GetWindowRect(hwnd,out var bounds)||!TryGetMonitor(MonitorFromWindow(hwnd,MonitorDefaultToNearest),out var monitor))return false;
        const int tolerance=16; // Allow for invisible native resize borders.
        return bounds.Right-bounds.Left>=monitor.Work.Right-monitor.Work.Left-tolerance&&
            bounds.Bottom-bounds.Top>=monitor.Work.Bottom-monitor.Work.Top-tolerance;
    }

    public static void BringToFront(Window window)
    {
        if(window.WindowState==WindowState.Minimized)window.WindowState=WindowState.Normal;
        bool wasTopmost=window.Topmost;
        window.Topmost=true;
        try{window.Activate();}
        finally{window.Topmost=wasTopmost;}
    }

    private static Rect ToRect(RectNative rect)=>new(rect.Left,rect.Top,rect.Right-rect.Left,rect.Bottom-rect.Top);
    private static double ScaleFor(nint hwnd)=>GetDpiForWindow(hwnd) is uint dpi and >0?dpi/96d:1;
    private static bool TryGetMonitor(nint monitor,out MonitorInfo info)
    {
        info=new(){Size=(uint)Marshal.SizeOf<MonitorInfo>()};
        return monitor!=0&&GetMonitorInfo(monitor,ref info);
    }

    /// <summary>Call before Show, while the invoking application's window is still foreground.</summary>
    public static void PlaceNearForeground(Window window)
    {
        window.Dispatcher.VerifyAccess();
        nint foreground = GetForegroundWindow();
        nint monitor = MonitorFromWindow(foreground, MonitorDefaultToNearest);
        Place(window, monitor, true);
    }

    /// <summary>Bottom-right of the primary taskbar monitor, respecting its work area and DPI.</summary>
    public static void PlaceNearTray(Window window)
    {
        window.Dispatcher.VerifyAccess();
        nint taskbar=FindWindow("Shell_TrayWnd",null);
        Place(window,MonitorFromWindow(taskbar!=0?taskbar:GetForegroundWindow(),MonitorDefaultToNearest),true);
    }

    /// <summary>Uses mouse location and the work area on that monitor; no caret-access hooks.</summary>
    public static void PlaceNearCursor(Window window)
    {
        window.Dispatcher.VerifyAccess();
        if(!GetCursorPos(out PointNative cursor)) { PlaceNearForeground(window); return; }
        nint hwnd=new WindowInteropHelper(window).EnsureHandle();
        nint monitor=MonitorFromPoint(cursor,MonitorDefaultToNearest);
        var info=new MonitorInfo {Size=(uint)Marshal.SizeOf<MonitorInfo>()};
        if(monitor==0 || !GetMonitorInfo(monitor,ref info)) { PlaceNearForeground(window); return; }
        // Moving the native HWND first lets PerMonitorV2/WPF update its DPI before sizing.
        SetWindowPos(hwnd,0,cursor.X,cursor.Y,0,0,NoZOrder|NoActivate|0x0001);
        uint dpi=GetDpiForWindow(hwnd);
        double scale=(dpi==0?96:dpi)/96d;
        var work=new Rect(info.Work.Left,info.Work.Top,info.Work.Right-info.Work.Left,info.Work.Bottom-info.Work.Top);
        var bounds=CalculateCursorBounds(work,new Point(cursor.X,cursor.Y),new Size(window.Width*scale,window.Height*scale),12*scale);
        SetWindowPos(hwnd,0,(int)bounds.X,(int)bounds.Y,(int)bounds.Width,(int)bounds.Height,NoZOrder|NoActivate);
    }

    /// <summary>Pure physical-pixel geometry; flips above/left near monitor edges and clamps.</summary>
    public static Rect CalculateCursorBounds(Rect workAreaPixels,Point cursorPixels,Size desiredPixels,double gapPixels=12)
    {
        if(workAreaPixels.IsEmpty || workAreaPixels.Width<=0 || workAreaPixels.Height<=0)throw new ArgumentException("Invalid work area.");
        double width=Math.Clamp(desiredPixels.Width,1,workAreaPixels.Width);
        double height=Math.Clamp(desiredPixels.Height,1,workAreaPixels.Height);
        double x=cursorPixels.X+gapPixels;
        double y=cursorPixels.Y+gapPixels;
        if(x+width>workAreaPixels.Right)x=cursorPixels.X-gapPixels-width;
        if(y+height>workAreaPixels.Bottom)y=cursorPixels.Y-gapPixels-height;
        x=Math.Clamp(x,workAreaPixels.Left,workAreaPixels.Right-width);
        y=Math.Clamp(y,workAreaPixels.Top,workAreaPixels.Bottom-height);
        return new Rect(Math.Round(x),Math.Round(y),Math.Round(width),Math.Round(height));
    }

    public static void ClampToWorkArea(Window window)
    {
        window.Dispatcher.VerifyAccess();
        if (window.WindowState != WindowState.Normal) return;
        nint hwnd = new WindowInteropHelper(window).EnsureHandle();
        Place(window, MonitorFromWindow(hwnd, MonitorDefaultToNearest), false);
    }

    private static void Place(Window window, nint monitor, bool nearEdge)
    {
        nint hwnd = new WindowInteropHelper(window).EnsureHandle();
        var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
        if (monitor == 0 || !GetMonitorInfo(monitor, ref info))
        {
            Rect area = SystemParameters.WorkArea;
            window.Left = Math.Max(area.Left, Math.Min(window.Left, area.Right - window.Width));
            window.Top = Math.Max(area.Top, Math.Min(window.Top, area.Bottom - window.Height));
            return;
        }
        GetWindowRect(hwnd, out RectNative current);
        // Move first, then use this window's new monitor DPI. WPF handles WM_DPICHANGED.
        if (nearEdge)
            SetWindowPos(hwnd, 0, info.Work.Left + 12, info.Work.Top + 12, 0, 0, NoZOrder | NoActivate | 0x0001);
        uint dpi = GetDpiForWindow(hwnd);
        double scale = (dpi == 0 ? 96 : dpi) / 96d;
        int margin = (int)Math.Round(12 * scale);
        int availableWidth = Math.Max(1, info.Work.Right - info.Work.Left);
        int availableHeight = Math.Max(1, info.Work.Bottom - info.Work.Top);
        int width = Math.Min(availableWidth, Math.Max(1, (int)Math.Round(window.Width * scale)));
        int height = Math.Min(availableHeight, Math.Max(1, (int)Math.Round(window.Height * scale)));
        int x = nearEdge ? info.Work.Right - width - margin : current.Left;
        int y = nearEdge ? info.Work.Bottom - height - margin : current.Top;
        x = Math.Clamp(x, info.Work.Left, Math.Max(info.Work.Left, info.Work.Right - width));
        y = Math.Clamp(y, info.Work.Top, Math.Max(info.Work.Top, info.Work.Bottom - height));
        SetWindowPos(hwnd, 0, x, y, width, height, NoZOrder | NoActivate);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PointNative { public int X,Y; }
    [DllImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool GetCursorPos(out PointNative point);
    [DllImport("user32.dll")]private static extern nint MonitorFromPoint(PointNative point,uint flags);
    [StructLayout(LayoutKind.Sequential)]
    private struct RectNative { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct MonitorInfo
    {
        public uint Size;
        public RectNative Monitor,Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string Device;
    }
    [return:MarshalAs(UnmanagedType.Bool)] private delegate bool MonitorCallback(nint monitor,nint dc,nint bounds,nint state);
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(nint dc,nint clip,MonitorCallback callback,nint state);
    [DllImport("user32.dll",EntryPoint="FindWindowW",CharSet=CharSet.Unicode)] private static extern nint FindWindow(string className,string? title);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool IsZoomed(nint window);
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint window, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint window, out RectNative rectangle);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);
}



