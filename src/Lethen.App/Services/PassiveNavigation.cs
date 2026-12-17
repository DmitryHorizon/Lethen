using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Lethen.App.ViewModels;
using Lethen.App.Views;

namespace Lethen.App.Services;

sealed class PassiveNavigation : IDisposable
{
    readonly QuickWindow _window;
    readonly ListBox _list;
    readonly HookProc _callback;
    readonly ForegroundProc _foregroundCallback;
    nint _foregroundHook;
    readonly HashSet<uint> _held=[]; // Accessed only on the hook dispatcher.
    readonly TaskCompletionSource<Dispatcher> _worker=new(TaskCreationOptions.RunContinuationsAsynchronously);
    readonly Thread _thread;
    ShellViewModel? _model;
    sealed record Context(nint Target,bool SymbolsOpen);
    Context? _context;
    nint _hook;
    bool _stopping;
    volatile bool _disposed;
    public bool IsAttached=>Interlocked.CompareExchange(ref _hook,0,0)!=0;

    public PassiveNavigation(QuickWindow window)
    {
        _window=window;_list=(ListBox)window.FindName("HistoryList");_callback=Keyboard;_foregroundCallback=ForegroundChanged;
        _thread=new Thread(()=>{_worker.SetResult(Dispatcher.CurrentDispatcher);Dispatcher.Run();}){IsBackground=true,Name="Lethen Quick navigation"};
        _thread.Start();
        window.IsVisibleChanged+=Visibility;window.Activated+=Activated;window.DataContextChanged+=DataContextChanged;Subscribe();
    }
    void Post(Action action)
    {
        if(_worker.Task.IsCompletedSuccessfully){var d=_worker.Task.Result;if(!d.HasShutdownStarted)d.BeginInvoke(action);}
        else _=_worker.Task.ContinueWith(t=>{if(!t.Result.HasShutdownStarted)t.Result.BeginInvoke(action);},TaskScheduler.Default);
    }
    void Subscribe()
    {
        if(_model is not null)_model.Symbols.PropertyChanged-=SymbolsChanged;
        _model=_window.DataContext as ShellViewModel;
        if(_model is not null)_model.Symbols.PropertyChanged+=SymbolsChanged;
    }
    void DataContextChanged(object sender,DependencyPropertyChangedEventArgs e){Subscribe();Refresh();}
    void SymbolsChanged(object? sender,System.ComponentModel.PropertyChangedEventArgs e){if(e.PropertyName==nameof(SymbolsViewModel.IsOpen))Refresh();}
    void Visibility(object sender,DependencyPropertyChangedEventArgs e)=>Refresh();
    void Activated(object? sender,EventArgs e)=>Stop();
    void Refresh()
    {
        if(_disposed)return;
        if(!_window.IsVisible||_window.IsActive){Stop();return;}
        var context=new Context(GetForegroundWindow(),_model?.Symbols.IsOpen==true);Volatile.Write(ref _context,context);
        Post(()=>
        {
            if(_disposed||!ReferenceEquals(Volatile.Read(ref _context),context))return;
            // Always replace the registration: a stale handle cannot prove Windows
            // still owns the hook, and a missing key-up must not poison a later opening.
            Detach();_held.Clear();_stopping=false;_hook=SetWindowsHookEx(13,_callback,0,0);
            if(_foregroundHook==0)_foregroundHook=SetWinEventHook(3,3,0,_foregroundCallback,0,0,0);
        });
    }
    void ForegroundChanged(nint registration,uint eventId,nint hwnd,int objectId,int childId,uint thread,uint time)
    {
        var context=Volatile.Read(ref _context);
        if(_disposed||context is null||context.SymbolsOpen||hwnd!=context.Target||GetForegroundWindow()!=context.Target)return;
        // Switching foreground previously detached the keyboard hook permanently while Quick stayed visible.
        // Only resume for the original caller; never intercept keys in an unrelated window.
        if(_stopping||_hook==0){Detach();_held.Clear();_stopping=false;_hook=SetWindowsHookEx(13,_callback,0,0);}
    }
    void StopForeground(){if(_foregroundHook!=0){UnhookWinEvent(_foregroundHook);_foregroundHook=0;}}
    nint Keyboard(int code,nint message,nint data)
    {
        if(code<0)return CallNextHookEx(0,code,message,data);
        uint key=(uint)Marshal.ReadInt32(data);
        if(key is not (0x26 or 0x28 or 0x0D or 0x1B))return CallNextHookEx(0,code,message,data);
        bool up=message==0x101||message==0x105;
        if(up&&_held.Remove(key)){if(_stopping&&_held.Count==0)Detach();return 1;}
        var context=Volatile.Read(ref _context);
        if(_stopping||up||context is null||context.SymbolsOpen)return CallNextHookEx(0,code,message,data);
        if(GetForegroundWindow()!=context.Target){_stopping=true;if(_held.Count==0)Detach();return CallNextHookEx(0,code,message,data);}
        foreach(int vk in new[]{0x10,0x11,0x12,0x5B,0x5C})if((GetAsyncKeyState(vk)&0x8000)!=0)return CallNextHookEx(0,code,message,data);
        bool first=_held.Add(key);
        if(first||key is 0x26 or 0x28)
            _window.Dispatcher.BeginInvoke(()=>{if(ReferenceEquals(Volatile.Read(ref _context),context))Route(key);},DispatcherPriority.Input);
        return 1;
    }
    void Route(uint key)
    {
        var context=Volatile.Read(ref _context);
        if(context is null||!_window.IsVisible||_window.IsActive||GetForegroundWindow()!=context.Target)return;
        if(key==0x1B){_window.Hide();return;}
        if(_window.DataContext is not ShellViewModel model||model.Symbols.IsOpen)return;
        if(key is 0x26 or 0x28)
        {
            if(_list.Items.Count==0)return;
            int next=_list.SelectedIndex<0?0:Math.Clamp(_list.SelectedIndex+(key==0x28?1:-1),0,_list.Items.Count-1);
            _list.SelectedIndex=next;_list.ScrollIntoView(_list.Items[next]);
        }
        else if(key==0x0D&&model.Paste.CanExecute(null))model.Paste.Execute(null);
    }
    void Stop()
    {
        Volatile.Write(ref _context,null);
        Post(()=>{StopForeground();_stopping=true;if(_held.Count==0)Detach();});
    }
    void Detach(){if(_hook!=0){UnhookWindowsHookEx(_hook);_hook=0;}}
    public void Dispose()
    {
        if(_disposed)return;_disposed=true;Volatile.Write(ref _context,null);
        _window.IsVisibleChanged-=Visibility;_window.Activated-=Activated;_window.DataContextChanged-=DataContextChanged;
        if(_model is not null)_model.Symbols.PropertyChanged-=SymbolsChanged;
        Post(()=>{StopForeground();Detach();_held.Clear();Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Send);GC.KeepAlive(_callback);});
    }
    delegate void ForegroundProc(nint hook,uint eventId,nint hwnd,int objectId,int childId,uint thread,uint time);
    [DllImport("user32.dll")]static extern nint SetWinEventHook(uint min,uint max,nint module,ForegroundProc callback,uint process,uint thread,uint flags);
    [DllImport("user32.dll")]static extern bool UnhookWinEvent(nint hook);
    delegate nint HookProc(int code,nint message,nint data);
    [DllImport("user32.dll",EntryPoint="SetWindowsHookExW",SetLastError=true)]static extern nint SetWindowsHookEx(int kind,HookProc callback,nint module,uint thread);
    [DllImport("user32.dll")]static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")]static extern nint CallNextHookEx(nint hook,int code,nint message,nint data);
    [DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")]static extern nint GetForegroundWindow();
}
