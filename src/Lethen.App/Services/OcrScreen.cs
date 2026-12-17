using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Lethen.App.Services;

public readonly record struct ScreenArea(int Left,int Top,int Width,int Height)
{
    public int Right=>checked(Left+Width);
    public int Bottom=>checked(Top+Height);
    public static ScreenArea Between(int x1,int y1,int x2,int y2)=>new(Math.Min(x1,x2),Math.Min(y1,y2),checked((int)Math.Abs((long)x1-x2)),checked((int)Math.Abs((long)y1-y2)));
    public void Validate(int maximumPixels=12_000_000){if(Width<2||Height<2||Width>32000||Height>32000||(long)Width*Height>maximumPixels)throw new InvalidOperationException("OcrAreaTooLarge");}
}

internal static class OcrScreen
{
    public static IReadOnlyList<ScreenArea> Monitors()
    {
        var result=new List<ScreenArea>();MonitorCallback callback=(nint monitor,nint dc,ref NativeRect rect,nint data)=>{if(result.Count>=64)return false;result.Add(new(rect.Left,rect.Top,rect.Right-rect.Left,rect.Bottom-rect.Top));return true;};
        if(!EnumDisplayMonitors(0,0,callback,0)||result.Count==0)throw new Win32Exception("OcrCaptureFailed");return result;
    }
    public static (int X,int Y) Cursor(){if(!GetCursorPos(out var point))throw new Win32Exception("OcrCaptureFailed");return(point.X,point.Y);}
    public static void Place(nint window,ScreenArea monitor)=>SetWindowPos(window,(nint)(-1),monitor.Left,monitor.Top,monitor.Width,monitor.Height,0x10);
    public static OcrPixels Capture(ScreenArea area)=>CapturePixels(area,0);
    internal static OcrPixels CaptureOwnWindow(nint window,int width,int height)
    {
        GetWindowThreadProcessId(window,out uint process);if(window==0||process!=(uint)Environment.ProcessId)throw new InvalidOperationException("Synthetic capture requires our own window");
        return CapturePixels(new ScreenArea(0,0,width,height),window);
    }
    internal static System.Windows.Media.Imaging.BitmapSource CaptureForEditor(ScreenArea area)
    {
        byte[] pixels=CaptureBgra(area,0,ScreenshotDocument.MaximumPixels);
        try{var bitmap=System.Windows.Media.Imaging.BitmapSource.Create(area.Width,area.Height,96,96,System.Windows.Media.PixelFormats.Bgr32,null,pixels,area.Width*4);bitmap.Freeze();return bitmap;}
        finally{Array.Clear(pixels);}
    }
    private static OcrPixels CapturePixels(ScreenArea area,nint sourceWindow)
    {
        var bgra=CaptureBgra(area,sourceWindow,12_000_000);
        try{byte[] rgb=new byte[checked(area.Width*area.Height*3)];for(int from=0,to=0;from<bgra.Length;from+=4,to+=3){rgb[to]=bgra[from+2];rgb[to+1]=bgra[from+1];rgb[to+2]=bgra[from];}return new(area.Width,area.Height,rgb);}
        finally{Array.Clear(bgra);}
    }
    private static byte[] CaptureBgra(ScreenArea area,nint sourceWindow,int maximumPixels)
    {
        area.Validate(maximumPixels);nint screen=0,dc=0,bitmap=0,old=0;byte[]? bgra=null;
        try
        {
            screen=GetDC(sourceWindow);if(screen==0)throw new Win32Exception("OcrCaptureFailed");dc=CreateCompatibleDC(screen);if(dc==0)throw new Win32Exception("OcrCaptureFailed");
            var info=new BitmapInfo{Size=40,Width=area.Width,Height=-area.Height,Planes=1,BitCount=32};
            bitmap=CreateDIBSection(screen,ref info,0,out var pixels,0,0);if(bitmap==0||pixels==0)throw new Win32Exception("OcrCaptureFailed");
            old=SelectObject(dc,bitmap);if(old==0||old==(nint)(-1)||!BitBlt(dc,0,0,area.Width,area.Height,screen,area.Left,area.Top,0x40CC0020))throw new Win32Exception("OcrCaptureFailed");
            bgra=new byte[checked(area.Width*area.Height*4)];Marshal.Copy(pixels,bgra,0,bgra.Length);return bgra;
        }
        finally
        {
            if(old!=0&&old!=(nint)(-1)&&dc!=0)SelectObject(dc,old);
            if(bitmap!=0)DeleteObject(bitmap);if(dc!=0)DeleteDC(dc);if(screen!=0)ReleaseDC(sourceWindow,screen);
        }
    }
    [StructLayout(LayoutKind.Sequential)]private struct NativeRect{public int Left,Top,Right,Bottom;}
    [StructLayout(LayoutKind.Sequential)]private struct NativePoint{public int X,Y;}
    [StructLayout(LayoutKind.Sequential)]private struct BitmapInfo{public int Size,Width,Height;public short Planes,BitCount;public int Compression,ImageSize,XPels,YPels,Used,Important;}
    private delegate bool MonitorCallback(nint monitor,nint dc,ref NativeRect rectangle,nint data);
    [DllImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool EnumDisplayMonitors(nint dc,nint clip,MonitorCallback callback,nint data);
    [DllImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool SetWindowPos(nint window,nint after,int x,int y,int width,int height,uint flags);
    [DllImport("user32.dll")]private static extern uint GetWindowThreadProcessId(nint window,out uint process);
    [DllImport("user32.dll")]private static extern nint GetDC(nint window);
    [DllImport("user32.dll")]private static extern int ReleaseDC(nint window,nint dc);
    [DllImport("gdi32.dll")]private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")]private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")]private static extern bool DeleteObject(nint value);
    [DllImport("gdi32.dll")]private static extern nint SelectObject(nint dc,nint value);
    [DllImport("gdi32.dll")]private static extern nint CreateDIBSection(nint dc,ref BitmapInfo bitmap,uint usage,out nint bits,nint section,uint offset);
    [DllImport("gdi32.dll")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool BitBlt(nint dc,int x,int y,int width,int height,nint source,int sourceX,int sourceY,uint mode);
}
