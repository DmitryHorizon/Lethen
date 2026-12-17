using Lethen.Windows;

internal static class PasteStateChecks
{
    internal static int Run()
    {
        int passed=0;
        void Check(bool condition,string name){if(!condition)throw new InvalidOperationException(name);passed++;Console.WriteLine("PASS "+name);}
        try
        {
            Task<ClipboardPasteResult> Attempt(FakePlatform p,Func<bool>? cancelled=null)=>PasteAttemptRunner.RunAsync(p,200,7,1,cancelled??(()=>false),()=>{p.Ticks++;p.Tick?.Invoke(p);return Task.CompletedTask;});
            var p=new FakePlatform{Foreground=200};var result=Attempt(p).GetAwaiter().GetResult();
            Check(result.Success&&p.Sent==1&&p.Activations==0,"already-active target receives one input batch");

            p=new(){Tick=x=>{if(x.Ticks==2)x.Foreground=200;}};result=Attempt(p).GetAwaiter().GetResult();
            Check(result.Success&&p.Ticks==2&&p.Activations==1&&p.Sent==1,"cross-thread activation can complete after multiple polls");
            p=new(){Tick=x=>x.Foreground=x.Ticks==1?0:200};result=Attempt(p).GetAwaiter().GetResult();
            Check(result.Success&&p.Ticks==2,"transient zero foreground during activation is awaited");

            p=new(){Foreground=300};result=Attempt(p).GetAwaiter().GetResult();
            Check(result.Reason=="PasteFocusChanged"&&p.Activations==0&&p.Sent==0,"unrelated initial foreground prevents activation");
            p=new(){Tick=x=>x.Foreground=300};result=Attempt(p).GetAwaiter().GetResult();
            Check(result.Reason=="PasteFocusChanged"&&p.Sent==0,"external foreground interruption aborts activation wait");
            p=new(){Tick=x=>x.Sequence++};result=Attempt(p).GetAwaiter().GetResult();
            Check(result.Reason=="PasteClipboardChanged"&&p.Sent==0,"new clipboard sequence aborts before injection");
            p=new(){Tick=x=>x.TargetProcess=9};result=Attempt(p).GetAwaiter().GetResult();
            Check(result.Reason=="PasteTargetUnavailable"&&p.Sent==0,"reused target HWND with another PID is rejected");
            p=new(){Tick=x=>x.TargetExists=false};result=Attempt(p).GetAwaiter().GetResult();
            Check(result.Reason=="PasteTargetUnavailable"&&p.Sent==0,"destroyed target is rejected");

            p=new(){Foreground=200,Held=true,Tick=x=>{if(x.Ticks==3)x.Held=false;}};result=Attempt(p).GetAwaiter().GetResult();
            Check(result.Success&&p.Ticks==3&&p.Sent==1,"held modifiers or mouse delay paste until release");
            p=new();result=Attempt(p).GetAwaiter().GetResult();
            Check(result.Reason=="PasteActivationFailed"&&p.Ticks==38&&p.Sent==0,"activation timeout is bounded and explains fallback");
            p=new(){Foreground=200,Held=true};result=Attempt(p).GetAwaiter().GetResult();
            Check(result.Reason=="PasteInputHeld"&&p.Ticks==38&&p.Sent==0,"held-input timeout never queues Ctrl+V");

            foreach(uint count in new uint[]{0,2}){
                p=new(){Foreground=200,SendCount=count};result=Attempt(p).GetAwaiter().GetResult();
                Check(result.Reason=="PasteInputBlocked"&&p.Releases==(count==0?0:1),"blocked or partial SendInput reports failure and balances injected keys");
            }
            p=new();result=Attempt(p,()=>p.Ticks>0).GetAwaiter().GetResult();
            Check(result.Reason=="PasteCancelled"&&p.Sent==0,"disposal cancels a pending activation");
            p=new(){Foreground=200,OnProbe=x=>x.Sequence++};result=Attempt(p).GetAwaiter().GetResult();
            Check(result.Reason=="PasteClipboardChanged"&&p.Sent==0,"last sequence check closes the input-release probe race");
            p=new(){Foreground=200,OnProbe=x=>x.Foreground=300};result=Attempt(p).GetAwaiter().GetResult();
            Check(result.Reason=="PasteFocusChanged"&&p.Sent==0,"last foreground check prevents pasting into a changed target");
            p=new(){TargetProcess=1};result=Attempt(p).GetAwaiter().GetResult();
            Check(result.Reason=="PasteTargetUnavailable"&&p.Sent==0,"own process is never accepted as external paste target");
            p=new(){TargetProcess=9};result=PasteAttemptRunner.RunAsync(p,200,7,1,()=>false,()=>Task.CompletedTask,expectedPid:2).GetAwaiter().GetResult();
            Check(result.Reason=="PasteTargetUnavailable"&&p.Activations==0&&p.Sent==0,"target HWND reused before paste call is rejected using remembered PID");
            p=new(){ActivationAllowed=false};result=Attempt(p).GetAwaiter().GetResult();
            Check(result.Reason=="PasteActivationFailed"&&p.Sent==0,"native activation refusal is surfaced");

            p=new(){Foreground=200};
            result=PasteAttemptRunner.RunAsync(p,200,7,1,()=>false,()=>Task.CompletedTask,
                fieldStillFocused:()=>false).GetAwaiter().GetResult();
            Check(result.Reason=="PasteFieldChanged"&&p.Sent==0,"wrong field in the right window receives no paste");
            p=new(){Foreground=200};bool prepared=false;
            result=PasteAttemptRunner.RunAsync(p,200,7,1,()=>false,()=>Task.CompletedTask,
                prepareField:()=>{prepared=true;return true;},fieldStillFocused:()=>!prepared).GetAwaiter().GetResult();
            Check(result.Reason=="PasteFieldChanged"&&p.Sent==0,"field change after restoring the selection aborts paste");
            p=new(){Foreground=200};
            result=PasteAttemptRunner.RunAsync(p,200,7,1,()=>false,()=>Task.CompletedTask,
                prepareField:()=>false,fieldStillFocused:()=>true).GetAwaiter().GetResult();
            Check(result.Reason=="PasteFieldChanged"&&p.Sent==0,"failed selection restoration falls back to copying");
            uint sequence=6;bool closed=false;
            uint stamp=RestoreSequenceStamp.CloseAndRead(100,()=>{closed=true;sequence=7;return true;},()=>{if(!closed)throw new InvalidOperationException("Sequence read before close");return sequence;},()=>100);
            Check(stamp==7,"restore records finalized sequence after CloseClipboard");
            stamp=RestoreSequenceStamp.CloseAndRead(100,()=>true,()=>7,()=>300);
            Check(stamp==0,"external writer after close cannot become the restored item");
            int reads=0;stamp=RestoreSequenceStamp.CloseAndRead(100,()=>true,()=>++reads==1?7u:8u,()=>100);
            Check(stamp==0,"sequence movement while checking owner invalidates restore stamp");
            reads=0;stamp=RestoreSequenceStamp.CloseAndRead(100,()=>false,()=>{reads++;return 7;},()=>100);
            Check(stamp==0&&reads==0,"failed CloseClipboard never authorizes paste");
            Console.WriteLine($"PASS {passed} paste state checks. Synthetic platform only; no native Clipboard, focus or input APIs called.");
            return 0;
        }
        catch(Exception ex){Console.Error.WriteLine("FAIL paste state checks: "+ex.Message);return 1;}
    }

    private sealed class FakePlatform:IPastePlatform
    {
        public uint Sequence{get;set;}=7;
        public nint Foreground{get;set;}=100;
        internal uint TargetProcess=2,SendCount=4;
        internal bool TargetExists=true,ActivationAllowed=true,Held;
        internal int Activations,Ticks,Sent,Releases;
        internal Action<FakePlatform>? Tick,OnProbe;
        public bool IsWindow(nint window)=>window==200&&TargetExists;
        public uint ProcessId(nint window)=>window==200?TargetProcess:window==100?1u:3u;
        public bool Activate(nint window){Activations++;return ActivationAllowed;}
        public bool InputHeld{get{OnProbe?.Invoke(this);return Held;}}
        public uint SendPaste(){Sent++;return SendCount;}
        public void ReleasePartialPaste()=>Releases++;
    }
}
