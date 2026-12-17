using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Lethen.App.Services;

/// <summary>Keeps the caller's field active until the user explicitly enters search.</summary>
internal sealed class QuickWindowInput : IDisposable
{
    private const int NoActivate = 0x08000000;
    private readonly bool _monitorOutsideClicks;
    private readonly Window _window;
    private readonly TextBox _search;
    private readonly MouseCallback _mouseCallback;
    private HwndSource? _source;
    private nint _mouseHook;
    private bool _disposed;
    private readonly HashSet<ButtonBase> _passiveButtons = [];

    public QuickWindowInput(Window window, TextBox search, bool monitorOutsideClicks)
    {
        _monitorOutsideClicks = monitorOutsideClicks;
        _window = window;
        _search = search;
        _mouseCallback = OnMouse;
        window.PreviewMouseDown += PreventButtonFocus;
        window.Activated += RestoreButtonFocus;
        window.PreviewMouseUp += RestoreButtonFocus;
        window.SourceInitialized += SourceInitialized;
        window.IsVisibleChanged += VisibilityChanged;
    }

    private void PreventButtonFocus(object sender, MouseButtonEventArgs args)
    {
        if (_window.IsActive) return;
        for (DependencyObject? element = args.OriginalSource as DependencyObject; element is not null; element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element))
        {
            if (element is not ButtonBase button || !button.Focusable) continue;
            button.SetCurrentValue(UIElement.FocusableProperty, false);
            _passiveButtons.Add(button);
            break;
        }
    }

    private void RestoreButtonFocus(object? sender, EventArgs args)
    {
        foreach (var button in _passiveButtons) button.SetCurrentValue(UIElement.FocusableProperty, true);
        _passiveButtons.Clear();
    }

    private void SourceInitialized(object? sender, EventArgs args)
    {
        _source = HwndSource.FromHwnd(new WindowInteropHelper(_window).Handle);
        _source.AddHook(WindowMessage);
        SetPassive(true);
    }

    private void VisibilityChanged(object sender, DependencyPropertyChangedEventArgs args)
    {
        if (_window.IsVisible)
        {
            SetPassive(true);
            // This hook observes only button-down locations while the picker is open.
            // It never consumes events or reads another application's contents.
            if (_monitorOutsideClicks) _mouseHook = SetWindowsHookEx(14, _mouseCallback, 0, 0);
        }
        else
        {
            StopMouseHook();
            RestoreButtonFocus(null, EventArgs.Empty);
            SetPassive(true);
        }
    }

    private nint WindowMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message != 0x0021 || _window.IsActive) return 0; // WM_MOUSEACTIVATE
        if (_search.IsVisible && GetCursorPos(out var point))
        {
            Point local = _search.PointFromScreen(new Point(point.X, point.Y));
            if (new Rect(_search.RenderSize).Contains(local))
            {
                SetPassive(false);
                return 0; // Let Windows activate the search normally.
            }
        }
        handled = true;
        return 3; // MA_NOACTIVATE: deliver the click without switching foreground.
    }

    public void ActivateSearch()
    {
        SetPassive(false);
        _window.Activate();
        _search.Focus();
    }

    private void SetPassive(bool passive)
    {
        if (_source is null || _source.IsDisposed) return;
        long style = GetWindowLongPtr(_source.Handle, -20).ToInt64();
        SetWindowLongPtr(_source.Handle, -20, (nint)(passive ? style | NoActivate : style & ~NoActivate));
    }

    private nint OnMouse(int code, nint message, nint data)
    {
        if (code >= 0 && message.ToInt64() is 0x0201 or 0x0204 or 0x0207 or 0x020B)
        {
            var point = Marshal.PtrToStructure<NativePoint>(data);
            nint target = WindowFromPoint(point);
            GetWindowThreadProcessId(target, out uint process);
            if (process != (uint)Environment.ProcessId)
                _window.Dispatcher.BeginInvoke(() => { if (!_disposed && _window.IsVisible) _window.Hide(); }, DispatcherPriority.Input);
        }
        return CallNextHookEx(0, code, message, data);
    }

    private void StopMouseHook()
    {
        if (_mouseHook != 0) UnhookWindowsHookEx(_mouseHook);
        _mouseHook = 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopMouseHook();
        _source?.RemoveHook(WindowMessage);
        RestoreButtonFocus(null, EventArgs.Empty);
        _window.PreviewMouseDown -= PreventButtonFocus;
        _window.Activated -= RestoreButtonFocus;
        _window.PreviewMouseUp -= RestoreButtonFocus;
        _window.SourceInitialized -= SourceInitialized;
        _window.IsVisibleChanged -= VisibilityChanged;
        GC.KeepAlive(_mouseCallback);
    }

    private delegate nint MouseCallback(int code, nint message, nint data);
    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
    [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW")] private static extern nint SetWindowsHookEx(int kind, MouseCallback callback, nint module, uint thread);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll")] private static extern nint WindowFromPoint(NativePoint point);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
}
