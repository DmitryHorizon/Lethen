using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Shell;

namespace Lethen.Windows;

/// <summary>Keeps custom-chrome icon changes visible to the Windows taskbar.</summary>
public static class WindowTaskbarIcon
{
    public static void Track(Window window)
    {
        window.VerifyAccess();
        if(window.WindowStyle!=WindowStyle.None||WindowChrome.GetWindowChrome(window) is null)return;
        if(new WindowInteropHelper(window).Handle!=0)Attach();
        else window.SourceInitialized+=Initialized;

        void Initialized(object? sender,EventArgs args)
        {
            window.SourceInitialized-=Initialized;
            Attach();
        }
        void Attach()
        {
            var source=HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
            // WindowChrome handles WM_SETICON with WS_VISIBLE temporarily removed.
            // That suppresses the taskbar refresh as well as the caption repaint.
            // These windows have no native caption, so keep visibility unchanged.
            source.AddHook(SetIcon);
        }
    }

    private static nint SetIcon(nint hwnd,int message,nint wParam,nint lParam,ref bool handled)
    {
        if(message!=0x80)return 0;
        handled=true;
        // WPF still owns and releases the icon handles.
        return DefWindowProc(hwnd,message,wParam,lParam);
    }

    [DllImport("user32.dll",EntryPoint="DefWindowProcW")]
    private static extern nint DefWindowProc(nint hwnd,int message,nint wParam,nint lParam);
}
