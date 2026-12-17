using System.Runtime.CompilerServices;

[assembly:InternalsVisibleTo("Lethen.Windows.Tests")]

namespace Lethen.Windows;

public sealed record ClipboardPasteResult(bool Success,string? Reason);

// The same control flow is exercised with a synthetic platform in tests. No
// production path bypasses the native identity, foreground or sequence checks.
internal interface IPastePlatform
{
    uint Sequence {get;}
    nint Foreground {get;}
    bool IsWindow(nint window);
    uint ProcessId(nint window);
    bool Activate(nint window);
    bool InputHeld {get;}
    uint SendPaste();
    void ReleasePartialPaste();
}

internal static class PasteAttemptRunner
{
    internal static async Task<ClipboardPasteResult> RunAsync(IPastePlatform platform,nint target,uint expectedSequence,uint ownProcess,
        Func<bool> cancelled,Func<Task> delay,uint expectedPid=0,
        Func<bool>? prepareField=null,Func<bool>? fieldStillFocused=null)
    {
        ClipboardPasteResult Failure(string key)=>new(false,key);
        if(cancelled())return Failure("PasteCancelled");
        if(expectedSequence==0||platform.Sequence!=expectedSequence)return Failure("PasteClipboardChanged");
        if(target==0||!platform.IsWindow(target))return Failure("PasteTargetUnavailable");
        uint targetProcess=platform.ProcessId(target);
        if(targetProcess==0||targetProcess==ownProcess||(expectedPid!=0&&targetProcess!=expectedPid))return Failure("PasteTargetUnavailable");
        nint foreground=platform.Foreground;
        if(foreground!=target&&platform.ProcessId(foreground)!=ownProcess)return Failure("PasteFocusChanged");
        if(foreground!=target&&!platform.Activate(target))return Failure("PasteActivationFailed");

        // Cross-thread SetForegroundWindow activation is asynchronous. While it
        // completes, our own window (or a transient zero HWND) can still appear as
        // foreground. Abort if any other external application takes foreground.
        // https://devblogs.microsoft.com/oldnewthing/20161118-00/?p=94745/
        bool waitingForField=false;
        for(int attempt=0;attempt<38;attempt++)
        {
            if(cancelled())return Failure("PasteCancelled");
            if(platform.Sequence!=expectedSequence)return Failure("PasteClipboardChanged");
            if(!platform.IsWindow(target)||platform.ProcessId(target)!=targetProcess)return Failure("PasteTargetUnavailable");
            foreground=platform.Foreground;
            if(foreground!=target)
            {
                if(foreground!=0&&platform.ProcessId(foreground)!=ownProcess)return Failure("PasteFocusChanged");
                await delay().ConfigureAwait(false);continue;
            }
            // The double-click mouse button must also be released before Ctrl+V.
            if(platform.InputHeld){await delay().ConfigureAwait(false);continue;}
            if (fieldStillFocused?.Invoke() == false)
            {
                waitingForField=true;
                await delay().ConfigureAwait(false);
                continue;
            }
            if (prepareField?.Invoke() == false) return Failure("PasteFieldChanged");
            // Recheck after the release probe, immediately before queuing input.
            if(cancelled())return Failure("PasteCancelled");
            if(platform.Sequence!=expectedSequence)return Failure("PasteClipboardChanged");
            if(platform.Foreground!=target)return Failure("PasteFocusChanged");
            if(!platform.IsWindow(target)||platform.ProcessId(target)!=targetProcess)return Failure("PasteTargetUnavailable");
            if (fieldStillFocused?.Invoke() == false) return Failure("PasteFieldChanged");
            uint count=platform.SendPaste();
            if(count==4)return new(true,null);
            if(count>0)platform.ReleasePartialPaste();
            return Failure("PasteInputBlocked");
        }
        return Failure(waitingForField?"PasteFieldChanged":platform.Foreground==target?"PasteInputHeld":"PasteActivationFailed");
    }
}

internal static class RestoreSequenceStamp
{
    internal static uint CloseAndRead(nint expectedOwner,Func<bool> close,Func<uint> sequence,Func<nint> owner)
    {
        if(!close())return 0;
        // Sample the published state, after CloseClipboard has completed any
        // format finalization. Never adopt a concurrent external writer's data.
        uint first=sequence();nint currentOwner=owner();uint last=sequence();
        return first!=0&&first==last&&currentOwner==expectedOwner?last:0;
    }
}
