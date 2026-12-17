using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Lethen.Windows;

/// <summary>Owns the notification icon and hotkey. Create and dispose on the UI thread.</summary>
public sealed partial class NativeShell : IDisposable
{
    private const uint TrayMessage = 0x8001;
    private const int HotkeyMessage = 0x0312;
    private readonly HwndSource _source;
    private readonly Dispatcher _dispatcher;
    private readonly uint _taskbarCreated;
    private readonly ForegroundTargetTracker _targetTracker = new();
    private ContextMenu? _menu;
    public nint LastExternalForeground => _targetTracker.LastTarget;
    private nint _icon;
    private NotifyIconData _data;
    private bool _disposed;
    private bool _pickerEscapeCaptured;
    private int _voiceHotkeyId;
    private int _ocrHotkeyId;
    private uint _voiceModifiers, _voiceKey;
    private uint _ocrModifiers, _ocrKey;
    private int _hotkeyId;
    private uint _modifiers, _key;
    private string[] _labels = ["Quick View", "Library", "Settings", "Exit"];

    public event Action? VoiceRequested;
    public event Action? OcrRequested;
    public event Action? PickerCancelRequested;
    public event Action? TrayClickRequested;
    public event Action? QuickViewRequested;
    public event Action? LibraryRequested;
    public event Action? SettingsRequested;
    public event Action? ExitRequested;
    public event Action? PauseRequested;
    public event Action? ClearRequested;
    private string _pauseLabel="Pause capture", _clearLabel="Clear history";
    public void SetHistoryMenuLabels(string pause,string clear) { VerifyAccess(); _pauseLabel=pause; _clearLabel=clear; }
    public bool IsTrayAvailable { get; private set; }
    public nint Handle => _source.Handle;
    public Func<uint,uint,bool>? RecordHotkey {get;set;}

    public NativeShell(string iconPath)
    {
        _dispatcher = Dispatcher.CurrentDispatcher;
        _icon = LoadImage(0, iconPath, 1, 0, 0, 0x0010 | 0x0040);
        if (_icon == 0) { _targetTracker.Dispose(); throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot load the Lethen icon."); }
        try
        {
            // A top-level (not message-only) HWND is required for TaskbarCreated broadcasts.
            _source = new HwndSource(new HwndSourceParameters("Lethen.Shell")
            {
                Width = 0, Height = 0, WindowStyle = unchecked((int)0x80000000),
                ExtendedWindowStyle = 0x80, ParentWindow = 0
            });
            _source.AddHook(WndProc);
            _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
            if (_taskbarCreated == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
            _data = new NotifyIconData
            {
                Size = (uint)Marshal.SizeOf<NotifyIconData>(),
                Window = _source.Handle, Id = 1, Flags = 1 | 2 | 4 | 0x80,
                CallbackMessage = TrayMessage, Icon = _icon,
                Tip = "Lethen", Info = "", InfoTitle = ""
            };
            AddTrayIcon();
        }
        catch
        {
            _targetTracker.Dispose();
            _source?.Dispose();
            DestroyIcon(_icon);
            _icon = 0;
            throw;
        }
    }

    public void SetMenuLabels(string quick, string library, string settings, string exit)
    {
        VerifyAccess();
        _labels = [quick, library, settings, exit];
    }

    /// <summary>A failed replacement keeps the previously registered shortcut active.</summary>
    public bool TrySetHotkey(uint modifiers, uint key, out int error)
    {
        VerifyAccess();
        modifiers &= ~0x4000u;
        if (!Lethen.Core.AppSettings.IsSupportedHotkey(modifiers,key))
        {
            error = 87;
            return false;
        }
        if (_hotkeyId != 0 && _modifiers == modifiers && _key == key)
        {
            error = 0;
            return true;
        }
        int candidate = _hotkeyId == 0x510 ? 0x511 : 0x510;
        if (!RegisterConfiguredHotkey(candidate,modifiers,key,out error))return false;
        ReleaseConfiguredHotkey(_hotkeyId);
        _hotkeyId = candidate;
        _modifiers = modifiers;
        _key = key;
        error = 0;
        return true;
    }

    public bool TrySetVoiceHotkey(bool enabled, uint modifiers, uint key)
    {
        VerifyAccess();
        if (!enabled)
        {
            ReleaseConfiguredHotkey(_voiceHotkeyId);
            _voiceHotkeyId = 0;
            return true;
        }
        if (!Lethen.Core.AppSettings.IsSupportedHotkey(modifiers, key)) return false;
        if (_voiceHotkeyId != 0 && modifiers == _voiceModifiers && key == _voiceKey) return true;
        int candidate = _voiceHotkeyId == 0x512 ? 0x513 : 0x512;
        if (!RegisterConfiguredHotkey(candidate,modifiers,key,out _))return false;
        ReleaseConfiguredHotkey(_voiceHotkeyId);
        _voiceHotkeyId = candidate;
        _voiceModifiers = modifiers;
        _voiceKey = key;
        return true;
    }

    public bool TrySetOcrHotkey(bool enabled, uint modifiers, uint key)
    {
        VerifyAccess();
        if (!enabled)
        {
            ReleaseConfiguredHotkey(_ocrHotkeyId);
            _ocrHotkeyId = 0;
            return true;
        }
        if (!Lethen.Core.AppSettings.IsSupportedHotkey(modifiers, key)) return false;
        if (_ocrHotkeyId != 0 && modifiers == _ocrModifiers && key == _ocrKey) return true;
        int candidate = _ocrHotkeyId == 0x515 ? 0x516 : 0x515;
        if (!RegisterConfiguredHotkey(candidate,modifiers,key,out _))return false;
        ReleaseConfiguredHotkey(_ocrHotkeyId);
        _ocrHotkeyId = candidate;
        _ocrModifiers = modifiers;
        _ocrKey = key;
        return true;
    }

    public void CapturePickerEscape(bool capture)
    {
        VerifyAccess();
        if (_pickerEscapeCaptured == capture) return;
        if (capture) _pickerEscapeCaptured = RegisterHotKey(_source.Handle, 0x514, 0x4000, 0x1B);
        else { UnregisterHotKey(_source.Handle, 0x514); _pickerEscapeCaptured = false; }
    }

    private void AddTrayIcon()
    {
        _data.Version = 0;
        IsTrayAvailable = ShellNotifyIcon(0, ref _data) || ShellNotifyIcon(1, ref _data);
        if (IsTrayAvailable)
        {
            _data.Version = 4;
            // Legacy callback handling remains available if the shell rejects version 4.
            if (!ShellNotifyIcon(4, ref _data)) _data.Version = 0;
        }
    }

    private nint WndProc(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (_disposed) return 0;
        if (_taskbarCreated != 0 && (uint)message == _taskbarCreated)
        {
            AddTrayIcon();
        }
        else if (message == HotkeyMessage && _hotkeyId != 0 && (int)wParam == _hotkeyId)
        {
            handled = true;
            DispatchHotkey(_modifiers,_key,QuickViewRequested);
        }
        else if (message == HotkeyMessage && _voiceHotkeyId != 0 && (int)wParam == _voiceHotkeyId)
        {
            handled = true;
            DispatchHotkey(_voiceModifiers,_voiceKey,VoiceRequested);
        }
        else if (message == HotkeyMessage && _ocrHotkeyId != 0 && (int)wParam == _ocrHotkeyId)
        {
            handled = true;
            DispatchHotkey(_ocrModifiers,_ocrKey,OcrRequested);
        }
        else if(message==HotkeyMessage&&_screenshotHotkeyId!=0&&(int)wParam==_screenshotHotkeyId)
        {
            handled=true;
            DispatchHotkey(_screenshotModifiers,_screenshotKey,ScreenshotRequested);
        }
        else if (message == HotkeyMessage && (int)wParam == 0x514)
        {
            handled = true;
            PickerCancelRequested?.Invoke();
        }
        else if ((uint)message == TrayMessage)
        {
            uint notification = _data.Version == 4 ? (uint)((long)lParam & 0xFFFF) : (uint)lParam;
            handled = true;
            if (notification is 0x400 or 0x401 || (_data.Version != 4 && notification == 0x202))
                TrayClickRequested?.Invoke();
            else if (notification == 0x7B || (_data.Version != 4 && notification == 0x205))
                OpenMenu();
        }
        return 0;
    }

    private void DispatchHotkey(uint modifiers,uint key,Action? action)
    {
        if(RecordHotkey?.Invoke(modifiers,key)!=true)action?.Invoke();
    }

    private void OpenMenu()
    {
        if (_menu is { IsOpen: true }) { _menu.IsOpen=false; return; }
        var menu = new ContextMenu
        {
            Placement = PlacementMode.MousePoint,
            StaysOpen = false,
            Padding = new Thickness(6),
            MinWidth = 220,
            FontFamily = new FontFamily("Segoe UI Variable, Segoe UI"),
            FontSize = 14
        };
        if (Application.Current is not null)
        {
            menu.SetResourceReference(Control.BackgroundProperty,"Surface");
            menu.SetResourceReference(Control.ForegroundProperty,"Ink");
            menu.SetResourceReference(Control.BorderBrushProperty,"Border");
        }
        // The theme can set its own popup animation, so override it locally.
        menu.Resources[SystemParameters.MenuPopupAnimationKey] = PopupAnimation.None;
        if (Application.Current is not null) Application.Current.Resources[SystemParameters.MenuPopupAnimationKey] = PopupAnimation.None;
        menu.SetResourceReference(FrameworkElement.StyleProperty, "TrayContextMenuStyle");
        bool selected=false;
        void Add(string label,Action action)
        {
            var item=new MenuItem {Header=label};
            item.SetResourceReference(FrameworkElement.StyleProperty,"TrayMenuItemStyle");
            if(Application.Current is not null) item.SetResourceReference(Control.ForegroundProperty,"Ink");
            item.Click+=(_,_) =>
            {
                selected=true;
                menu.IsOpen=false;
                // Allow the popup to close before the requested window takes focus.
                _dispatcher.BeginInvoke(()=> { if(!_disposed) action(); },DispatcherPriority.Background);
            };
            menu.Items.Add(item);
        }
        Add(_labels[0],()=>QuickViewRequested?.Invoke());
        Add(_labels[1],()=>LibraryRequested?.Invoke());
        menu.Items.Add(new Separator());
        Add(_pauseLabel,()=>PauseRequested?.Invoke());
        Add(_clearLabel,()=>ClearRequested?.Invoke());
        menu.Items.Add(new Separator());
        Add(_labels[2],()=>SettingsRequested?.Invoke());
        Add(_labels[3],()=>ExitRequested?.Invoke());
        menu.Closed+=(_,_) =>
        {
            if(ReferenceEquals(_menu,menu)) _menu=null;
            if(!selected && !_disposed) ShellNotifyIcon(3,ref _data);
        };
        _targetTracker.CaptureCurrent();
        SetForegroundWindow(_source.Handle);
        _menu=menu;
        menu.IsOpen=true;
    }

    private void VerifyAccess()
    {
        _dispatcher.VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    public void Dispose()
    {
        _dispatcher.VerifyAccess();
        if (_disposed) return;
        ReleaseConfiguredHotkey(_screenshotHotkeyId);
        _disposed = true;
        if (_menu is not null) _menu.IsOpen=false;
        _targetTracker.Dispose();
        ReleaseConfiguredHotkey(_voiceHotkeyId);
        ReleaseConfiguredHotkey(_ocrHotkeyId);
        UnregisterHotKey(_source.Handle, 0x514);
        ReleaseConfiguredHotkey(_hotkeyId);
        ShellNotifyIcon(2, ref _data);
        IsTrayAvailable = false;
        _source.RemoveHook(WndProc);
        _source.Dispose();
        if (_icon != 0) DestroyIcon(_icon);
        _icon = 0;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint Size;
        public nint Window;
        public uint Id, Flags, CallbackMessage;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags;
        public Guid Guid;
        public nint BalloonIcon;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X, Y; }

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShellNotifyIcon(uint message, ref NotifyIconData data);
    [DllImport("user32.dll", EntryPoint = "LoadImageW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint LoadImage(nint instance, string name, uint type, int cx, int cy, uint flags);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll", EntryPoint = "RegisterWindowMessageW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint RegisterWindowMessage(string text);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(nint window, int id);
    [DllImport("user32.dll")] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll", EntryPoint = "AppendMenuW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AppendMenu(nint menu, uint flags, nuint id, string? text);
    [DllImport("user32.dll")] private static extern uint TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint window, nint parameters);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);
}



 
/// <summary>Tracks only foreign foreground HWND/PID; no titles, input or Clipboard contents.</summary>
public sealed class ForegroundTargetTracker : IDisposable
{
    private readonly WinEventCallback _callback;
    private nint _hook, _last;
    private uint _process;
    private bool _disposed;
    public ForegroundTargetTracker()
    {
        _callback=OnForeground;
        CaptureCurrent();
        _hook=SetWinEventHook(3,3,0,_callback,0,0,2); // OUTOFCONTEXT | SKIPOWNPROCESS
    }
    public nint LastTarget
    {
        get
        {
            if(_disposed || _last==0 || !IsWindow(_last))return 0;
            GetWindowThreadProcessId(_last,out uint pid);
            return pid==_process && pid!=(uint)Environment.ProcessId?_last:0;
        }
    }
    public void CaptureCurrent()=>Consider(GetForegroundWindow());
    private void OnForeground(nint hook,uint evt,nint hwnd,int objectId,int childId,uint thread,uint time)
    { if(!_disposed)Consider(hwnd); }
    private void Consider(nint hwnd)
    {
        if(hwnd==0 || !IsWindow(hwnd) || !IsWindowVisible(hwnd))return;
        GetWindowThreadProcessId(hwnd,out uint pid);
        if(pid==0 || pid==(uint)Environment.ProcessId)return;
        var name=new System.Text.StringBuilder(256);
        GetClassName(hwnd,name,name.Capacity);
        if(name.ToString() is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Progman" or "WorkerW" or "#32768")return;
        _last=hwnd;_process=pid;
    }
    public void Dispose()
    {
        if(_disposed)return;_disposed=true;
        if(_hook!=0)UnhookWinEvent(_hook);
        _hook=0;_last=0;
        GC.KeepAlive(_callback);
    }
    private delegate void WinEventCallback(nint hook,uint evt,nint hwnd,int objectId,int childId,uint thread,uint time);
    [DllImport("user32.dll")]private static extern nint SetWinEventHook(uint minimum,uint maximum,nint module,WinEventCallback callback,uint process,uint thread,uint flags);
    [DllImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")]private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")]private static extern uint GetWindowThreadProcessId(nint window,out uint process);
    [DllImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool IsWindow(nint window);
    [DllImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll",EntryPoint="GetClassNameW",CharSet=CharSet.Unicode)]private static extern int GetClassName(nint window,System.Text.StringBuilder name,int length);
}

