using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using Microsoft.Win32;

namespace Lethen.Windows;

/// <summary>Documented DWM desktop Acrylic, with an opaque fallback and no system setting changes.</summary>
public static class WindowAppearance
{
    public static bool CanUseAcrylic
    {
        get
        {
            if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,22621)||SystemParameters.HighContrast||SystemParameters.IsRemoteSession)return false;
            if(GetSystemPowerStatus(out var power)&&power.EnergySaver==1)return false;
            try
            {
                using var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                return key?.GetValue("EnableTransparency") is not int enabled||enabled!=0;
            }
            catch(Exception ex) when(ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException){return false;}
        }
    }

    public static bool Apply(Window window,bool dark,bool acrylicRequested=false)
    {
        window.Dispatcher.VerifyAccess();
        nint hwnd=new WindowInteropHelper(window).EnsureHandle();
        bool acrylic=acrylicRequested&&CanUseAcrylic&&!window.AllowsTransparency;
        try
        {
            int darkValue=dark?1:0;DwmSetWindowAttribute(hwnd,20,ref darkValue,sizeof(int));
            int rounded=2;DwmSetWindowAttribute(hwnd,33,ref rounded,sizeof(int));
            var chrome=WindowChrome.GetWindowChrome(window);
            var glass=new Thickness(acrylic?-1:0);
            if(chrome is not null&&chrome.GlassFrameThickness!=glass)
            {
                var updated=(WindowChrome)chrome.CloneCurrentValue();updated.GlassFrameThickness=glass;WindowChrome.SetWindowChrome(window,updated);
            }
            int backdrop=acrylic?3:1; // DWMSBT_TRANSIENTWINDOW = Desktop Acrylic; DWMSBT_NONE = opaque.
            if(DwmSetWindowAttribute(hwnd,38,ref backdrop,sizeof(int))!=0)acrylic=false;
            var margins=acrylic?new Margins{Left=-1,Right=-1,Top=-1,Bottom=-1}:new Margins();
            if(DwmExtendFrameIntoClientArea(hwnd,ref margins)!=0)acrylic=false;
            if(HwndSource.FromHwnd(hwnd)?.CompositionTarget is {} target)target.BackgroundColor=acrylic?Colors.Transparent:dark?Colors.Black:Colors.White;
            else acrylic=false;
            if(!acrylic)
            {
                backdrop=1;DwmSetWindowAttribute(hwnd,38,ref backdrop,sizeof(int));
                margins=new Margins();DwmExtendFrameIntoClientArea(hwnd,ref margins);
                chrome=WindowChrome.GetWindowChrome(window);
                if(chrome is not null&&chrome.GlassFrameThickness!=new Thickness(0))
                {var updated=(WindowChrome)chrome.CloneCurrentValue();updated.GlassFrameThickness=new Thickness(0);WindowChrome.SetWindowChrome(window,updated);}
            }
            return acrylic;
        }
        catch(Exception ex) when(ex is DllNotFoundException or EntryPointNotFoundException or ExternalException){return false;}
    }
    public static void UseSystemCorners(Window window)
    {
        nint hwnd=new WindowInteropHelper(window).Handle;if(hwnd==0)return;
        int rounded=2;DwmSetWindowAttribute(hwnd,33,ref rounded,sizeof(int));
        int defaultBorder=-1;DwmSetWindowAttribute(hwnd,34,ref defaultBorder,sizeof(int));
    }
    /// <summary>Allows a WPF surface to draw antialiased corners over a transparent frame.</summary>
    public static bool UseCustomCorners(Window window)
    {
        nint hwnd=new WindowInteropHelper(window).Handle;
        if(hwnd==0||HwndSource.FromHwnd(hwnd)?.CompositionTarget is not {} target||
           WindowChrome.GetWindowChrome(window) is not {} chrome)return false;
        var frame=(WindowChrome)chrome.CloneCurrentValue();
        frame.GlassFrameThickness=new Thickness(-1);
        WindowChrome.SetWindowChrome(window,frame);
        var margins=new Margins{Left=-1,Right=-1,Top=-1,Bottom=-1};
        if(DwmExtendFrameIntoClientArea(hwnd,ref margins)!=0)
        {
            WindowChrome.SetWindowChrome(window,chrome);
            return false;
        }
        int square=1;DwmSetWindowAttribute(hwnd,33,ref square,sizeof(int));
        int noBorder=unchecked((int)0xFFFFFFFE);DwmSetWindowAttribute(hwnd,34,ref noBorder,sizeof(int));
        target.BackgroundColor=Colors.Transparent;
        return true;
    }
    [StructLayout(LayoutKind.Sequential)]private struct Margins{public int Left,Right,Top,Bottom;}
    [StructLayout(LayoutKind.Sequential)]private struct PowerStatus{public byte AC,Battery,Percent,EnergySaver;public uint LifeSeconds,FullLifeSeconds;}
    [DllImport("kernel32.dll")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool GetSystemPowerStatus(out PowerStatus status);
    [DllImport("dwmapi.dll")]private static extern int DwmSetWindowAttribute(nint hwnd,uint attribute,ref int value,int size);
    [DllImport("dwmapi.dll")]private static extern int DwmExtendFrameIntoClientArea(nint hwnd,ref Margins margins);
}
