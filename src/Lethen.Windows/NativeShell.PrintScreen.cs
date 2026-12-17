using System.Runtime.InteropServices;

namespace Lethen.Windows;

public sealed partial class NativeShell
{
    private const uint PrintScreenKey=0x2C;
    private KeyboardHookProc? _printScreenCallback;
    private nint _printScreenHook;
    private int _printScreenHotkeyId;
    private PrintScreenGesture _printScreenGesture;

    private bool RegisterConfiguredHotkey(int id,uint modifiers,uint key,out int error)
    {
        if(RegisterHotKey(_source.Handle,id,modifiers|0x4000,key))
        {
            error=0;
            return true;
        }

        error=Marshal.GetLastWin32Error();
        if(modifiers!=0||key!=PrintScreenKey||_printScreenHook!=0)return false;

        // Windows can reserve bare Print Screen even when its screen snipping toggle is off.
        // Install a listener only for an explicit assignment when native registration failed.
        _printScreenCallback=HandlePrintScreen;
        _printScreenHook=SetWindowsHookEx(13,_printScreenCallback,0,0);
        if(_printScreenHook==0)
        {
            error=Marshal.GetLastWin32Error();
            _printScreenCallback=null;
            return false;
        }
        _printScreenGesture=default;
        _printScreenHotkeyId=id;
        error=0;
        return true;
    }

    private void ReleaseConfiguredHotkey(int id)
    {
        if(id==0)return;
        if(id!=_printScreenHotkeyId)
        {
            UnregisterHotKey(_source.Handle,id);
            return;
        }
        UnhookWindowsHookEx(_printScreenHook);
        _printScreenHook=0;
        _printScreenHotkeyId=0;
        _printScreenCallback=null;
        _printScreenGesture=default;
    }

    private nint HandlePrintScreen(int code,nint message,nint data)
    {
        if(code<0||_printScreenHotkeyId==0||(uint)Marshal.ReadInt32(data)!=PrintScreenKey)
            return CallNextHookEx(0,code,message,data);
        bool released=(int)message is 0x101 or 0x105;
        if(!released&&(int)message is not (0x100 or 0x104))return CallNextHookEx(0,code,message,data);

        var (handled,activate)=_printScreenGesture.Update(released,
            IsKeyDown(0x10)||IsKeyDown(0x11)||IsKeyDown(0x12)||IsKeyDown(0x5B)||IsKeyDown(0x5C));
        if(activate)PostMessage(_source.Handle,HotkeyMessage,_printScreenHotkeyId,(nint)(PrintScreenKey<<16));
        return handled?1:CallNextHookEx(0,code,message,data);
    }

    private static bool IsKeyDown(int key)=>GetAsyncKeyState(key)<0;

    internal struct PrintScreenGesture
    {
        private bool _downSeen,_captured;

        internal (bool Handled,bool Activate) Update(bool released,bool hasModifiers)
        {
            if(!released)
            {
                if(!_downSeen){_downSeen=true;_captured=!hasModifiers;}
                return (_captured,false);
            }

            bool handled=_downSeen?_captured:!hasModifiers;
            this=default;
            return (handled,handled);
        }
    }

    private delegate nint KeyboardHookProc(int code,nint message,nint data);
    [DllImport("user32.dll",EntryPoint="SetWindowsHookExW",SetLastError=true)]
    private static extern nint SetWindowsHookEx(int kind,KeyboardHookProc callback,nint module,uint thread);
    [DllImport("user32.dll")]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")]
    private static extern nint CallNextHookEx(nint hook,int code,nint message,nint data);
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);
}
