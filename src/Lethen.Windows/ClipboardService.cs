using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Lethen.Core;

namespace Lethen.Windows;

/// <summary>Clipboard events are raised on a dedicated STA. Consumers must dispatch UI updates.</summary>
public sealed class ClipboardService : IDisposable
{
    private readonly Thread _thread;
    private readonly Func<string?,bool>? _sourceAllowed;
    private readonly TaskCompletionSource _initialized=new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Dispatcher? _dispatcher;
    private HwndSource? _window;
    private DispatcherTimer? _retry;
    private readonly Dictionary<string,uint> _ids=new(StringComparer.Ordinal);
    private uint _exclude,_history,_observedSequence,_latestSequence,_selfSequence;
    private int _attempt,_generation;
    private volatile bool _paused,_disposed;
    public bool IsPaused=>_paused;
    public uint CurrentSequence=>GetClipboardSequenceNumber();
    public uint LastRestoredSequence=>Volatile.Read(ref _selfSequence);
    public event Action<ClipboardSnapshot>? Captured;
    public event Action<string>? StatusChanged;

    public ClipboardService(Func<string?,bool>? sourceAllowed=null)
    {
        _sourceAllowed=sourceAllowed;
        _thread=new Thread(Run){IsBackground=true,Name="Lethen Clipboard STA"};
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        if(!_initialized.Task.Wait(TimeSpan.FromSeconds(5)))
        { _disposed=true; throw new TimeoutException("Clipboard initialization timed out."); }
        _initialized.Task.GetAwaiter().GetResult();
    }

    private void Run()
    {
        try
        {
            _dispatcher=Dispatcher.CurrentDispatcher;
            _window=new HwndSource(new HwndSourceParameters("Lethen.Clipboard")
            {ParentWindow=new nint(-3),Width=0,Height=0,WindowStyle=0});
            _window.AddHook(WindowProc);
            _ids["UnicodeText"]=13; _ids["CF_DIB"]=8; _ids["CF_DIBV5"]=17; _ids["CF_HDROP"]=15;
            foreach(var name in new[]{"HTML Format","Rich Text Format","PNG"}) _ids[name]=RegisterFormat(name);
            _exclude=RegisterFormat("ExcludeClipboardContentFromMonitorProcessing");
            _history=RegisterFormat("CanIncludeInClipboardHistory");
            _observedSequence=GetClipboardSequenceNumber();
            if(!AddClipboardFormatListener(_window.Handle)) throw new Win32Exception(Marshal.GetLastWin32Error());
            _retry=new DispatcherTimer(DispatcherPriority.Background,_dispatcher){Interval=TimeSpan.FromMilliseconds(40)};
            _retry.Tick+=(_,_)=>CaptureLatest();
            _initialized.TrySetResult();
            if(!_disposed) Dispatcher.Run();
        }
        catch(Exception ex) when(ex is not OutOfMemoryException)
        {
            if(!_initialized.TrySetException(ex)) Notify("ClipboardReadFailed");
        }
        finally
        {
            _retry?.Stop();
            if(_window is not null)
            {
                RemoveClipboardFormatListener(_window.Handle);
                _window.RemoveHook(WindowProc);_window.Dispose();
            }
        }
    }

    public void SetPaused(bool paused)
    {
        ObjectDisposedException.ThrowIf(_disposed,this);
        _paused=paused;Interlocked.Increment(ref _generation);
        _dispatcher?.BeginInvoke(()=>
        {
            _retry?.Stop();_observedSequence=GetClipboardSequenceNumber();
            Notify(paused?"CapturePaused":"CaptureActive");
        });
    }

    private nint WindowProc(nint hwnd,int message,nint wParam,nint lParam,ref bool handled)
    {
        if(message==0x031D && !_disposed)
        {
            handled=true;
            uint sequence=GetClipboardSequenceNumber();
            if(sequence==0 || sequence==_observedSequence) return 0;
            _latestSequence=sequence;
            if(_paused){_observedSequence=sequence;return 0;}
            if(sequence==_selfSequence && GetClipboardOwner()==_window!.Handle)
            {_observedSequence=sequence;return 0;}
            _attempt=0;
            _retry!.Stop();_retry.Interval=TimeSpan.FromMilliseconds(20);_retry.Start();
        }
        return 0;
    }

    private void CaptureLatest()
    {
        _retry!.Stop();
        if(_disposed || _paused) return;
        uint sequence=GetClipboardSequenceNumber();
        if(sequence==0 || sequence==_observedSequence) return;
        if(sequence!=_latestSequence){_latestSequence=sequence;_attempt=0;}
        int generation=Volatile.Read(ref _generation);
        if(!OpenClipboard(_window!.Handle))
        {
            if(++_attempt<5){_retry.Interval=TimeSpan.FromMilliseconds(40*_attempt);_retry.Start();}
            else Notify("ClipboardBusy");
            return;
        }
        ClipboardSnapshot? snapshot=null;
        bool recapture=false;
        try
        {
            sequence=GetClipboardSequenceNumber();
            if(sequence==0 || _paused || generation!=Volatile.Read(ref _generation)) return;
            if(sequence==_selfSequence && GetClipboardOwner()==_window.Handle) return;
            if(IsClipboardFormatAvailable(_exclude)) {Notify("ClipboardHistoryBlocked");return;}
            if(IsClipboardFormatAvailable(_history))
            {
                var marker=ReadBytes(_history,64);
                if(marker.Length<4 || BitConverter.ToUInt32(marker,0)!=1 || marker.AsSpan(4).IndexOfAnyExcept((byte)0)>=0)
                {Notify("ClipboardHistoryBlocked");return;}
            }
            string? source=ReadSourcePath();
            if(_sourceAllowed is not null && !_sourceAllowed(source)){Notify("ClipboardSourceExcluded");return;}
            var formats=new Dictionary<string,byte[]>(StringComparer.Ordinal);
            long bytes=0;
            foreach(var name in new[]{"HTML Format","Rich Text Format","UnicodeText","CF_HDROP"})
            {
                if(!IsClipboardFormatAvailable(_ids[name]))continue;
                var payload=ReadBytes(_ids[name],ClipboardPayloadValidator.MaximumBytes);
                if((bytes+=payload.Length)>ClipboardPayloadValidator.MaximumBytes)throw new InvalidDataException();
                formats[name]=payload;
            }
            // Synthesized DIB variants are redundant; retain the highest fidelity available image format.
            foreach(var name in new[]{"PNG","CF_DIBV5","CF_DIB"})
            {
                if(!IsClipboardFormatAvailable(_ids[name]))continue;
                var payload=ReadBytes(_ids[name],ClipboardPayloadValidator.MaximumBytes);
                if((bytes+=payload.Length)>ClipboardPayloadValidator.MaximumBytes)throw new InvalidDataException();
                formats[name]=payload;break;
            }
            uint after=GetClipboardSequenceNumber();
            // A delayed-render change invalidates this attempt. Do not label mixed data as a stable snapshot.
            if(after!=sequence || after==0)
            {
                recapture=after!=0 && ++_attempt<5;
                _latestSequence=after;
                Notify("ClipboardChanged");return;
            }
            snapshot=new ClipboardSnapshot(after,source,formats);
        }
        catch(Exception ex) when(ex is not OutOfMemoryException){Notify("ClipboardReadFailed");}
        finally
        {
            _observedSequence=recapture?sequence:GetClipboardSequenceNumber();
            CloseClipboard();
            if(recapture && !_paused && !_disposed)
            {_retry.Interval=TimeSpan.FromMilliseconds(40*_attempt);_retry.Start();}
        }
        if(snapshot is not null && !_paused && !_disposed && generation==Volatile.Read(ref _generation) && snapshot.Sequence==GetClipboardSequenceNumber())
        {
            try
            {
                // File admission is new-capture policy, not archive validation. Probe local metadata only after releasing the Clipboard lock.
                if(!ImageFileCaptureFilter.TryFilter(snapshot.Formats,out var captureFormats))
                {Notify("ClipboardUnsupported");return;}
                snapshot=snapshot with{Formats=captureFormats};
                // Decode and classify metadata only after releasing the system Clipboard lock.
                if(!ClipboardPayloadValidator.TryValidateAndDescribe(snapshot.Formats,out var text,out var kind))
                {Notify("ClipboardUnsupported");return;}
                if(!_paused && !_disposed && generation==Volatile.Read(ref _generation) && snapshot.Sequence==GetClipboardSequenceNumber())
                    Captured?.Invoke(snapshot with {PlainText=text,Kind=kind});
            }
            catch(Exception ex) when(ex is not OutOfMemoryException){Notify("ClipboardReadFailed");}
        }
    }

    public Task<bool> RestoreAsync(IReadOnlyDictionary<string,byte[]> formats,bool plainTextOnly=false,uint? expectedSequence=null)=>RestoreQueued(formats,plainTextOnly,expectedSequence,false);
    public Task<bool> RestoreScreenshotAsync(byte[] png)=>RestoreQueued(new Dictionary<string,byte[]>{{"PNG",png}},false,null,true);

    public Task<BitmapSource?> ReadScreenshotAsync(CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(_disposed,this);
        return _dispatcher!.InvokeAsync(ReadScreenshotOnSta,DispatcherPriority.Normal,token).Task;
    }

    private BitmapSource? ReadScreenshotOnSta()
    {
        uint sequence=GetClipboardSequenceNumber();
        foreach(var format in new[]{"PNG","CF_DIBV5","CF_DIB"})
        {
            byte[]? bytes=null;
            if(_disposed||!OpenClipboard(_window!.Handle))return null;
            try
            {
                if(GetClipboardSequenceNumber()!=sequence)return null;
                if(!IsClipboardFormatAvailable(_ids[format]))continue;
                bytes=ReadBytes(_ids[format],format=="PNG"?ClipboardPayloadValidator.MaximumBytes:ClipboardPayloadValidator.MaximumPasteBitmapBytes);
            }
            catch(Exception ex)when(ex is InvalidDataException or Win32Exception){continue;}
            finally{CloseClipboard();}
            try
            {
                if(ClipboardPayloadValidator.DecodePastedImage(format,bytes) is {} image)return image;
            }
            finally{Array.Clear(bytes);}
        }
        return null;
    }
    private Task<bool> RestoreQueued(IReadOnlyDictionary<string,byte[]> formats,bool plainTextOnly,uint? expectedSequence,bool screenshot)
    {
        ObjectDisposedException.ThrowIf(_disposed,this);
        // Copy before queueing: caller mutation must not race the native memory transfer.
        if(formats.Count==0 || formats.Count>ClipboardPayloadValidator.SupportedFormats.Count ||
            formats.Any(x=>x.Value is null || !ClipboardPayloadValidator.SupportedFormats.Contains(x.Key)) ||
            formats.Sum(x=>(long)x.Value.Length)>ClipboardPayloadValidator.MaximumBytes)return Task.FromResult(false);
        var copy=formats.ToDictionary(x=>x.Key,x=>x.Value.ToArray(),StringComparer.Ordinal);
        return _dispatcher!.InvokeAsync(()=>RestoreOnSta(copy,plainTextOnly,expectedSequence,screenshot)).Task;
    }

    private bool RestoreOnSta(Dictionary<string,byte[]> formats,bool plainTextOnly,uint? expectedSequence,bool screenshot)
    {
        if(_disposed)return false;
        if(!ClipboardPayloadValidator.TryValidateAndDescribe(formats,out string plain,out _))return false;
        if(plainTextOnly)
        {
            if(!formats.Keys.Any(x=>x is "UnicodeText" or "HTML Format" or "Rich Text Format"))return false;
            formats=new(StringComparer.Ordinal){{"UnicodeText",Encoding.Unicode.GetBytes(plain+"\0")}};
        }
        if(formats.TryGetValue("CF_HDROP",out var fileBytes))
        {
            if(!ClipboardPayloadValidator.TryFilePaths(fileBytes,out var paths) || paths.Any(p=>!File.Exists(p)&&!Directory.Exists(p)))
            {Notify("ClipboardFilesUnavailable");return false;}
        }
        // Only explicit screenshot transfer expands a validated PNG into a bitmap fallback.
        // It is not persisted or admitted through the ordinary payload-byte budget.
        if(screenshot){if(formats.Count!=1||!formats.TryGetValue("PNG",out var png))return false;formats["CF_DIB"]=ScreenshotClipboardPayload.CreateDib(png);}
        var allocated=new List<(uint Format,nint Handle)>();
        try
        {
            foreach(var pair in formats.OrderBy(x=>x.Key=="UnicodeText"?1:0))
            {
                if(!_ids.TryGetValue(pair.Key,out uint id))return false;
                nint handle=GlobalAlloc(0x0002,(nuint)pair.Value.Length);
                if(handle==0)throw new Win32Exception(Marshal.GetLastWin32Error());
                allocated.Add((id,handle));
                nint pointer=GlobalLock(handle);
                if(pointer==0)throw new Win32Exception(Marshal.GetLastWin32Error());
                try{Marshal.Copy(pair.Value,0,pointer,pair.Value.Length);}finally{GlobalUnlock(handle);}
            }
            if(!OpenClipboard(_window!.Handle)){Notify("ClipboardBusy");return false;}
            bool emptied=false,completed=false;
            uint publishedSequence=0;
            try
            {
                if(expectedSequence is {} expected && (expected==0 || GetClipboardSequenceNumber()!=expected))return false;
                if(!EmptyClipboard())return false;
                emptied=true;
                for(int i=0;i<allocated.Count;i++)
                {
                    var item=allocated[i];
                    if(SetClipboardData(item.Format,item.Handle)==0){Notify("ClipboardWriteFailed");return false;}
                    allocated[i]=(item.Format,0); // Windows now owns this allocation.
                }
                completed=true;
            }
            finally
            {
                publishedSequence=RestoreSequenceStamp.CloseAndRead(_window.Handle,CloseClipboard,GetClipboardSequenceNumber,GetClipboardOwner);
                if(emptied)
                {
                    Volatile.Write(ref _selfSequence,completed?publishedSequence:0);
                    _observedSequence=publishedSequence;
                }
            }
            if(!completed||publishedSequence==0){Notify("ClipboardWriteFailed");return false;}
            Notify("ClipboardCopied");return true;
        }
        catch(Exception ex) when(ex is not OutOfMemoryException){Notify("ClipboardWriteFailed");return false;}
        finally{foreach(var item in allocated)if(item.Handle!=0)GlobalFree(item.Handle);}
    }

    public sealed record PasteField(nint Handle, uint Thread, bool NativeEdit, (int Start, int End)? Selection);

    public static PasteField? RememberFocusedField(nint window)
    {
        uint thread = GetWindowThreadProcessId(window, out _);
        if (thread == 0) return null;
        nint focus = FocusedWindow(thread);
        if (focus == 0 || GetAncestor(focus, 2) != window) return null;
        var name = new StringBuilder(32);
        bool nativeEdit = GetClassName(focus, name, name.Capacity) > 0 && name.ToString() == "Edit";
        return new PasteField(focus, thread, nativeEdit, nativeEdit ? ReadEditSelection(focus) : null);
    }

    private static nint FocusedWindow(uint thread)
    {
        var info = new GuiThreadInfo { Size = (uint)Marshal.SizeOf<GuiThreadInfo>() };
        return GetGUIThreadInfo(thread, ref info) ? info.Focus : 0;
    }

    private static (int Start, int End)? ReadEditSelection(nint edit)
    {
        const uint GetSelection = 0x00B0, AbortIfHung = 2;
        if (SendMessageTimeout(edit, GetSelection, 0, 0, AbortIfHung, 35, out nint result) == 0 || result == -1)
            return null;
        uint packed = unchecked((uint)(long)result);
        return ((int)(packed & 0xFFFF), (int)(packed >> 16));
    }

    private static bool RestoreSelection(PasteField field)
    {
        if (field.Selection is not { } expected) return !field.NativeEdit;
        var current = ReadEditSelection(field.Handle);
        if (current == expected) return true;
        if (current is null || FocusedWindow(field.Thread) != field.Handle) return false;
        const uint SetSelection = 0x00B1, AbortIfHung = 2;
        return SendMessageTimeout(field.Handle, SetSelection, expected.Start, expected.End, AbortIfHung, 35, out _) != 0 &&
            ReadEditSelection(field.Handle) == expected;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public uint Size, Flags;
        public nint Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public int CaretLeft, CaretTop, CaretRight, CaretBottom;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint window, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint window, StringBuilder name, int maxCount);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessageTimeout(nint window, uint message, nint wParam, nint lParam, uint flags, uint timeout, out nint result);

    public static nint GetTargetWindow()=>GetForegroundWindow();
    public async Task<bool> PasteAsync(nint target)=>(await PasteWithResultAsync(target).ConfigureAwait(false)).Success;
    public Task<ClipboardPasteResult> PasteWithResultAsync(nint target,uint expectedPid=0,PasteField? field=null)
    {
        ObjectDisposedException.ThrowIf(_disposed,this);
        return PasteAttemptRunner.RunAsync(new NativePastePlatform(),target,Volatile.Read(ref _selfSequence),
            (uint)Environment.ProcessId,()=>_disposed,()=>Task.Delay(20),expectedPid,
            field is null ? null : () => RestoreSelection(field),
            field is null ? null : () => FocusedWindow(field.Thread)==field.Handle && GetAncestor(field.Handle,2)==target);
    }
    private sealed class NativePastePlatform:IPastePlatform
    {
        public uint Sequence=>GetClipboardSequenceNumber();
        public nint Foreground=>GetForegroundWindow();
        public bool IsWindow(nint window)=>ClipboardService.IsWindow(window);
        public uint ProcessId(nint window){GetWindowThreadProcessId(window,out uint process);return process;}
        public bool Activate(nint window)=>SetForegroundWindow(window);
        public bool InputHeld {
            get {
                ReadOnlySpan<int> keys=[0x01,0x02,0x10,0x11,0x12,0x5B,0x5C];
                foreach(int key in keys)if((GetAsyncKeyState(key)&0x8000)!=0)return true;
                return false;
            }
        }
        public uint SendPaste()
        {
            var inputs=new[]{Key(0x11,false),Key(0x56,false),Key(0x56,true),Key(0x11,true)};
            return SendInput((uint)inputs.Length,inputs,Marshal.SizeOf<Input>());
        }
        public void ReleasePartialPaste()
        {
            var releases=new[]{Key(0x56,true),Key(0x11,true)};
            SendInput((uint)releases.Length,releases,Marshal.SizeOf<Input>());
        }
    }
    private static Input Key(ushort key,bool up)=>new(){Type=1,Data=new InputUnion{Keyboard=new KeyboardInput{VirtualKey=key,Flags=up?2u:0}}};
    private void Notify(string key){try{StatusChanged?.Invoke(key);}catch(Exception ex) when(ex is not OutOfMemoryException){}}
    private static uint RegisterFormat(string name)
    {uint id=RegisterClipboardFormat(name);return id!=0?id:throw new Win32Exception(Marshal.GetLastWin32Error());}
    private static byte[] ReadBytes(uint format,int limit)
    {
        nint handle=GetClipboardData(format);if(handle==0)throw new InvalidDataException();
        ulong length=GlobalSize(handle).ToUInt64();if(length==0 || length>(ulong)limit)throw new InvalidDataException();
        nint pointer=GlobalLock(handle);if(pointer==0)throw new InvalidDataException();
        try{var bytes=new byte[(int)length];Marshal.Copy(pointer,bytes,0,bytes.Length);return bytes;}finally{GlobalUnlock(handle);}
    }
    private static string? ReadSourcePath()
    {
        nint owner=GetClipboardOwner();if(owner==0)return null;
        GetWindowThreadProcessId(owner,out uint processId);if(processId==0)return null;
        nint process=OpenProcess(0x1000,false,processId);if(process==0)return null;
        try{var path=new StringBuilder(32768);uint length=(uint)path.Capacity;return QueryFullProcessImageName(process,0,path,ref length)?path.ToString():null;}
        finally{CloseHandle(process);}
    }
    public void Dispose()
    {
        if(_disposed)return;_disposed=true;Interlocked.Increment(ref _generation);
        _dispatcher?.BeginInvokeShutdown(DispatcherPriority.Send);
        // A malicious delayed-render owner can block native GetClipboardData. Never block shutdown indefinitely.
        if(Thread.CurrentThread!=_thread)_thread.Join(250);
    }

    [StructLayout(LayoutKind.Sequential)]private struct KeyboardInput{public ushort VirtualKey,Scan;public uint Flags,Time;public nuint ExtraInfo;}
    [StructLayout(LayoutKind.Explicit,Size=32)]private struct InputUnion{[FieldOffset(0)]public KeyboardInput Keyboard;}
    [StructLayout(LayoutKind.Sequential)]private struct Input{public uint Type;public InputUnion Data;}
    [DllImport("user32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]private static extern bool AddClipboardFormatListener(nint hwnd);
    [DllImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool RemoveClipboardFormatListener(nint hwnd);
    [DllImport("user32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]private static extern bool OpenClipboard(nint hwnd);
    [DllImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool CloseClipboard();
    [DllImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool EmptyClipboard();
    [DllImport("user32.dll")]private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")]private static extern nint GetClipboardOwner();
    [DllImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")]private static extern nint GetClipboardData(uint format);
    [DllImport("user32.dll",SetLastError=true)]private static extern nint SetClipboardData(uint format,nint handle);
    [DllImport("user32.dll",EntryPoint="RegisterClipboardFormatW",CharSet=CharSet.Unicode,SetLastError=true)]private static extern uint RegisterClipboardFormat(string name);
    [DllImport("kernel32.dll",SetLastError=true)]private static extern nint GlobalAlloc(uint flags,nuint bytes);
    [DllImport("kernel32.dll",SetLastError=true)]private static extern nint GlobalLock(nint handle);
    [DllImport("kernel32.dll")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool GlobalUnlock(nint handle);
    [DllImport("kernel32.dll")]private static extern nuint GlobalSize(nint handle);
    [DllImport("kernel32.dll")]private static extern nint GlobalFree(nint handle);
    [DllImport("user32.dll")]private static extern uint GetWindowThreadProcessId(nint hwnd,out uint processId);
    [DllImport("kernel32.dll",SetLastError=true)]private static extern nint OpenProcess(uint access,[MarshalAs(UnmanagedType.Bool)]bool inherit,uint processId);
    [DllImport("kernel32.dll",EntryPoint="QueryFullProcessImageNameW",CharSet=CharSet.Unicode)][return:MarshalAs(UnmanagedType.Bool)]private static extern bool QueryFullProcessImageName(nint process,uint flags,StringBuilder path,ref uint size);
    [DllImport("kernel32.dll")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool CloseHandle(nint handle);
    [DllImport("user32.dll")]private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")]private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll",SetLastError=true)]private static extern uint SendInput(uint count,Input[] inputs,int size);
}

