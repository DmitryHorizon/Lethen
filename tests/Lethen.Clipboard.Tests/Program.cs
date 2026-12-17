using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;
using Lethen.Core;
using Lethen.Windows;

internal static class Program
{
    [STAThread] private static int Main(string[] args)
    {
        if(args.Contains("--capture-filter-only"))return ImageFileCaptureFilterChecks.Run();
        if(args.Contains("--validators-only")) return ValidatePayloads();
        // Never call Clipboard APIs until a private noninteractive station has been established.
        nint station=CreateWindowStation("Lethen.Tests."+Guid.NewGuid().ToString("N"),0,0x37F,0);
        if(station==0) { Console.Error.WriteLine("BLOCKED: Private station unavailable: "+Marshal.GetLastWin32Error()+". No Clipboard tests ran; no fallback."); return 2; }
        if(!SetProcessWindowStation(station)) throw new Win32Exception(Marshal.GetLastWin32Error(),"No fallback to WinSta0 allowed.");
        nint desktop=CreateDesktop("Default",0,0,0,0x1FF,0);
        if(desktop==0 || !SetThreadDesktop(desktop)) throw new Win32Exception(Marshal.GetLastWin32Error(),"Private desktop unavailable.");
        try { return RunIsolated(); }
        catch(Exception ex){Console.Error.WriteLine("FAIL "+ex);return 1;}
        // Process termination disposes its private station/desktop handles; never switch back and read user Clipboard.
    }

    private static int ValidatePayloads()
    {
        void Check(bool ok,string name) { if(!ok) throw new Exception(name); Console.WriteLine("PASS "+name); }
        var dib=new byte[44];
        BitConverter.GetBytes(40).CopyTo(dib,0); BitConverter.GetBytes(1).CopyTo(dib,4); BitConverter.GetBytes(1).CopyTo(dib,8);
        BitConverter.GetBytes((ushort)1).CopyTo(dib,12);BitConverter.GetBytes((ushort)32).CopyTo(dib,14);
        dib[40]=64;dib[41]=128;dib[42]=255;dib[43]=255;
        Check(ClipboardPayloadValidator.TryImage("CF_DIB",dib,out _,out _),"valid DIB");
        Check(!ClipboardPayloadValidator.TryImage("PNG",dib,out _,out _),"invalid PNG rejected");
        var huge=(byte[])dib.Clone();BitConverter.GetBytes(200000).CopyTo(huge,4);
        Check(!ClipboardPayloadValidator.TryImage("CF_DIB",huge,out _,out _),"decoded image size limit");
        Check(!ClipboardPayloadValidator.TryImage("CF_DIB",dib[..40],out _,out _),"truncated image rejected");
        var names=Encoding.Unicode.GetBytes(@"C:\Synthetic\one.txt"+"\0"+@"C:\Synthetic\two.txt"+"\0\0");
        var drop=new byte[20+names.Length];BitConverter.GetBytes(20u).CopyTo(drop,0);BitConverter.GetBytes(1u).CopyTo(drop,16);names.CopyTo(drop,20);
        Check(ClipboardPayloadValidator.TryFilePaths(drop,out var paths)&&paths.Length==2,"file links parsed without file I/O");
        Check(!ClipboardPayloadValidator.TryFilePaths(drop[..24],out _),"malformed file list rejected");
        Check(!ClipboardPayloadValidator.TryValidateAndDescribe(new Dictionary<string,byte[]>{{"Unknown",[1]}},out _,out _),"unknown payload rejected");
        Check(ClipboardPayloadValidator.TryValidateAndDescribe(new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes("synthetic Unicode\0")}},out var text,out _)&&text=="synthetic Unicode","Unicode validation");
        Console.WriteLine("PASS payload validators; no Clipboard APIs called.");return 0;
    }

    [MethodImpl(MethodImplOptions.NoInlining)] private static int RunIsolated()
    {
        using var owner=new HwndSource(new HwndSourceParameters("Synthetic clipboard producer"){Width=0,Height=0,ParentWindow=new nint(-3)});
        var captured=new ConcurrentQueue<ClipboardSnapshot>();
        using var ready=new AutoResetEvent(false);
        using var service=new ClipboardService();
        service.Captured+=s=>{captured.Enqueue(s);ready.Set();};
        service.StatusChanged+=s=>Console.WriteLine("STATUS "+s);
        byte[] Text(string s)=>Encoding.Unicode.GetBytes(s+"\0");
        void Drain(){while(captured.TryDequeue(out _)){} while(ready.WaitOne(0)){} }
        ClipboardSnapshot Next(){if(!ready.WaitOne(5000)||!captured.TryDequeue(out var s))throw new Exception("Capture timeout");return s;}
        void Quiet(string label){Thread.Sleep(300);if(!captured.IsEmpty)throw new Exception(label+" was captured");Console.WriteLine("PASS "+label);}
        void Write(Dictionary<string,byte[]> formats)=>WriteFormats(owner.Handle,formats);

        Write(new(){["UnicodeText"]=Text("synthetic first")});
        var first=Next();
        if(first.PlainText!="synthetic first")throw new Exception("Unicode capture mismatch");
        Console.WriteLine("PASS isolated Unicode capture");

        Write(new(){["UnicodeText"]=Text("excluded marker synthetic"),["ExcludeClipboardContentFromMonitorProcessing"]=[1]});
        Quiet("source exclusion marker");
        Write(new(){["UnicodeText"]=Text("history zero synthetic"),["CanIncludeInClipboardHistory"]=BitConverter.GetBytes(0u)});
        Quiet("history prohibition");
        Write(new(){["UnicodeText"]=Text("malformed marker synthetic"),["CanIncludeInClipboardHistory"]=[1]});
        Quiet("malformed history marker");

        Write(new(){["UnicodeText"]=Text("cloud flag local allowed"),["CanUploadToCloudClipboard"]=BitConverter.GetBytes(0u)});
        if(Next().PlainText!="cloud flag local allowed")throw new Exception("cloud flag incorrectly blocked local");
        Console.WriteLine("PASS cloud flag does not prohibit local history");

        service.SetPaused(true);Thread.Sleep(100);
        Write(new(){["UnicodeText"]=Text("while paused")});
        Quiet("pause");
        service.SetPaused(false);Thread.Sleep(200);
        Quiet("resume baseline does not import current");
        Write(new(){["UnicodeText"]=Text("after resume")});
        var resumed=Next();Console.WriteLine("PASS capture after resume");
        if(!service.RestoreAsync(resumed.Formats).GetAwaiter().GetResult())throw new Exception("Restore failed");
        Quiet("own restoration suppression");
        Write(new(){["UnicodeText"]=Text("next external copy")});
        if(Next().PlainText!="next external copy")throw new Exception("next external copy swallowed");
        Console.WriteLine("PASS external change after restoration");
        uint current=service.CurrentSequence;
        var replacement=new Dictionary<string,byte[]>{{"UnicodeText",Text("synthetic corrected entry")}};
        if(service.RestoreAsync(replacement,false,first.Sequence).GetAwaiter().GetResult()||service.CurrentSequence!=current)throw new Exception("Stale edit changed the Clipboard");
        if(!service.RestoreAsync(replacement,false,current).GetAwaiter().GetResult()||service.LastRestoredSequence==0)throw new Exception("Current edit did not replace Clipboard");
        Quiet("edited restoration suppression");
        if(service.RestoreAsync(resumed.Formats,false,current).GetAwaiter().GetResult())throw new Exception("Second stale edit was accepted");
        Console.WriteLine("PASS conditional edit restore updates current sequence and preserves newer external copies");

        var rich=new Dictionary<string,byte[]>{["UnicodeText"]=Text("styled synthetic"),["Rich Text Format"]=Encoding.ASCII.GetBytes(@"{\rtf1\ansi styled synthetic}"+'\0')};
        Write(rich);var richSnapshot=Next();
        if(!richSnapshot.Formats.ContainsKey("Rich Text Format"))throw new Exception("RTF lost");
        if(!service.RestoreAsync(richSnapshot.Formats,true).GetAwaiter().GetResult())throw new Exception("plain restore failed");
        uint rtf=RegisterClipboardFormat("Rich Text Format");
        if(IsClipboardFormatAvailable(rtf))throw new Exception("plain restore retained rich format");
        Quiet("plain restoration suppression");
        Console.WriteLine("PASS rich capture and plain-only restore");

        var shotData=new byte[3000*1800*4];for(int p=0;p<shotData.Length;p+=4){shotData[p]=35;shotData[p+1]=90;shotData[p+2]=140;shotData[p+3]=255;}
        var shotBitmap=System.Windows.Media.Imaging.BitmapSource.Create(3000,1800,96,96,System.Windows.Media.PixelFormats.Bgra32,null,shotData,3000*4);
        var shotEncoder=new System.Windows.Media.Imaging.PngBitmapEncoder();shotEncoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(shotBitmap));using var shotStream=new System.IO.MemoryStream();shotEncoder.Save(shotStream);var shotPng=shotStream.ToArray();
        if(!service.RestoreScreenshotAsync(shotPng).GetAwaiter().GetResult()||!IsClipboardFormatAvailable(8)||!IsClipboardFormatAvailable(RegisterClipboardFormat("PNG")))throw new Exception("Screenshot bitmap transfer failed");
        Quiet("large screenshot self-restoration suppression");Console.WriteLine("PASS isolated large screenshot publishes PNG and standard DIB without touching the interactive station");
        Array.Clear(shotData);Array.Clear(shotPng);

        var pixels=new byte[44]; // BITMAPINFOHEADER + one 32bit BGRA pixel
        BitConverter.GetBytes(40).CopyTo(pixels,0);BitConverter.GetBytes(1).CopyTo(pixels,4);BitConverter.GetBytes(1).CopyTo(pixels,8);
        BitConverter.GetBytes((ushort)1).CopyTo(pixels,12);BitConverter.GetBytes((ushort)32).CopyTo(pixels,14);
        pixels[40]=64;pixels[41]=128;pixels[42]=255;pixels[43]=255;
        Write(new(){["CF_DIB"]=pixels});
        if(!Next().Formats.ContainsKey("CF_DIB"))throw new Exception("DIB capture lost");
        Console.WriteLine("PASS bounded DIB capture");
        var huge=(byte[])pixels.Clone();BitConverter.GetBytes(200000).CopyTo(huge,4);
        Write(new(){["CF_DIB"]=huge});Quiet("oversized decoded image");

        using var memory=new MemoryHistoryStore();
        Write(new(){["UnicodeText"]=Text("-----BEGIN PRIVATE KEY----- synthetic-not-a-key")});
        if(memory.Add(Next()))throw new Exception("Known secret entered history");
        Console.WriteLine("PASS native capture to history admission rejects synthetic secret");
        Drain();
        Console.WriteLine("PASS private-station Clipboard integration; personal Clipboard was never accessed.");
        return 0;
    }

    private static void WriteFormats(nint owner,Dictionary<string,byte[]> formats)
    {
        bool opened=false;
        for(int i=0;i<20&&!opened;i++){opened=OpenClipboard(owner);if(!opened)Thread.Sleep(20);}
        if(!opened)throw new Win32Exception(Marshal.GetLastWin32Error());
        try{
            if(!EmptyClipboard())throw new Win32Exception(Marshal.GetLastWin32Error());
            foreach(var pair in formats){
                uint format=pair.Key switch{"UnicodeText"=>13,"CF_DIB"=>8,"CF_DIBV5"=>17,"CF_HDROP"=>15,_=>RegisterClipboardFormat(pair.Key)};
                nint handle=GlobalAlloc(0x42,(nuint)pair.Value.Length);
                if(handle==0)throw new OutOfMemoryException();
                nint pointer=GlobalLock(handle);
                if(pointer==0){GlobalFree(handle);throw new Win32Exception(Marshal.GetLastWin32Error());}
                Marshal.Copy(pair.Value,0,pointer,pair.Value.Length);GlobalUnlock(handle);
                if(SetClipboardData(format,handle)==0){GlobalFree(handle);throw new Win32Exception(Marshal.GetLastWin32Error());}
            }
        }finally{CloseClipboard();}
    }
    [DllImport("user32.dll",EntryPoint="CreateWindowStationW",CharSet=CharSet.Unicode,SetLastError=true)]static extern nint CreateWindowStation(string name,uint flags,uint access,nint attributes);
    [DllImport("user32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]static extern bool SetProcessWindowStation(nint station);
    [DllImport("user32.dll",EntryPoint="CreateDesktopW",CharSet=CharSet.Unicode,SetLastError=true)]static extern nint CreateDesktop(string name,nint device,nint mode,uint flags,uint access,nint attributes);
    [DllImport("user32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]static extern bool SetThreadDesktop(nint desktop);
    [DllImport("user32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]static extern bool OpenClipboard(nint owner);
    [DllImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)]static extern bool CloseClipboard();
    [DllImport("user32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]static extern bool EmptyClipboard();
    [DllImport("user32.dll",EntryPoint="RegisterClipboardFormatW",CharSet=CharSet.Unicode)]static extern uint RegisterClipboardFormat(string name);
    [DllImport("user32.dll",SetLastError=true)]static extern nint SetClipboardData(uint format,nint data);
    [DllImport("user32.dll")][return:MarshalAs(UnmanagedType.Bool)]static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("kernel32.dll",SetLastError=true)]static extern nint GlobalAlloc(uint flags,nuint bytes);
    [DllImport("kernel32.dll",SetLastError=true)]static extern nint GlobalLock(nint handle);
    [DllImport("kernel32.dll")][return:MarshalAs(UnmanagedType.Bool)]static extern bool GlobalUnlock(nint handle);
    [DllImport("kernel32.dll")]static extern nint GlobalFree(nint handle);
}


