using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Lethen.Windows;

/// <summary>Maximizes custom-chrome windows inside the current monitor's physical work area.</summary>
public static class WindowMaximization
{
    public static Rect CalculateBounds(Rect monitorPixels,Rect workPixels)
    {
        var work=Rect.Intersect(monitorPixels,workPixels);
        if(work.IsEmpty||work.Width<=0||work.Height<=0)throw new ArgumentException("Invalid monitor work area.");
        return new Rect(work.Left-monitorPixels.Left,work.Top-monitorPixels.Top,work.Width,work.Height);
    }

    public static void Attach(Window window)
    {
        window.Dispatcher.VerifyAccess();HwndSource? source=null;
        nint Hook(nint hwnd,int message,nint wParam,nint lParam,ref bool handled)
        {
            if(message!=0x0024||lParam==0)return 0; // WM_GETMINMAXINFO
            var monitor=MonitorFromWindow(hwnd,2);var info=new MonitorInfo{Size=Marshal.SizeOf<MonitorInfo>()};
            if(monitor==0||!GetMonitorInfo(monitor,ref info))return 0;
            var bounds=CalculateBounds(info.Monitor.ToRect(),info.Work.ToRect());
            var limits=Marshal.PtrToStructure<MinMaxInfo>(lParam);
            limits.MaxPosition=new(){X=(int)bounds.X,Y=(int)bounds.Y};
            limits.MaxSize=new(){X=(int)bounds.Width,Y=(int)bounds.Height};
            // Returning handled bypasses WPF's sizing handler, so retain its minimum-size contract.
            double scale=Math.Max(96,GetDpiForWindow(hwnd))/96d;
            limits.MinTrackSize.X=(int)Math.Min(bounds.Width,Math.Ceiling(window.MinWidth*scale));
            limits.MinTrackSize.Y=(int)Math.Min(bounds.Height,Math.Ceiling(window.MinHeight*scale));
            limits.MaxTrackSize.X=Math.Max(limits.MaxTrackSize.X,limits.MaxSize.X);
            limits.MaxTrackSize.Y=Math.Max(limits.MaxTrackSize.Y,limits.MaxSize.Y);
            Marshal.StructureToPtr(limits,lParam,false);handled=true;return 0;
        }
        void Initialize(object? sender,EventArgs args)
        {
            source=HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);source?.AddHook(Hook);
        }
        window.SourceInitialized+=Initialize;
        if(new WindowInteropHelper(window).Handle!=0)Initialize(null,EventArgs.Empty);
        window.Closed+=(_,_)=>{window.SourceInitialized-=Initialize;if(source is not null&&!source.IsDisposed)source.RemoveHook(Hook);source=null;};
    }
    [StructLayout(LayoutKind.Sequential)]private struct PointNative{public int X,Y;}
    [StructLayout(LayoutKind.Sequential)]private struct RectNative
    {
        public int Left,Top,Right,Bottom;
        public readonly Rect ToRect()=>new(Left,Top,Right-Left,Bottom-Top);
    }
    [StructLayout(LayoutKind.Sequential)]private struct MonitorInfo{public int Size;public RectNative Monitor,Work;public uint Flags;}
    [StructLayout(LayoutKind.Sequential)]private struct MinMaxInfo{public PointNative Reserved,MaxSize,MaxPosition,MinTrackSize,MaxTrackSize;}
    [DllImport("user32.dll")]private static extern nint MonitorFromWindow(nint hwnd,uint flags);
    [DllImport("user32.dll",EntryPoint="GetMonitorInfoW")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool GetMonitorInfo(nint monitor,ref MonitorInfo info);
    [DllImport("user32.dll")]private static extern uint GetDpiForWindow(nint hwnd);
}
