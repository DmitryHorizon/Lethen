using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lethen.Core;
using Lethen.Windows;

public static class Program
{
    [STAThread]private static int Main(string[] args)
    {
        try
        {
            if(args.Contains("--interactive"))return RunInteractiveSource();
            byte[] png=MakePng(640,480);
            using var history=new MemoryHistoryStore();
            Check(history.Add(new ClipboardSnapshot(1,null,new Dictionary<string,byte[]>{{"PNG",png}})),"synthetic PNG admitted");
            Check(ImageDragSource.TryCreate(history.Entries[0],out var data)&&data is not null,"memory-image drag source");
            TestVirtualFile(data!,png,640,480);
            var dib=new byte[40+640*480*4];
            BinaryPrimitives.WriteInt32LittleEndian(dib,40);BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(4),640);BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(8),480);
            BinaryPrimitives.WriteUInt16LittleEndian(dib.AsSpan(12),1);BinaryPrimitives.WriteUInt16LittleEndian(dib.AsSpan(14),32);
            Check(history.Add(new ClipboardSnapshot(2,null,new Dictionary<string,byte[]>{{"CF_DIB",dib}})),"synthetic DIB admitted");
            Check(ImageDragSource.TryCreate(history.Entries[0],out var dibData),"DIB converted to PNG drag");
            var contents=Format("FileContents",0,TYMED.TYMED_ISTREAM);dibData!.GetData(ref contents,out var dibMedium);
            try{AssertDimensions(ReadStream(dibMedium),640,480);}finally{ReleaseStgMedium(ref dibMedium);}
            Check(true,"DIB export keeps original dimensions");
            AssertSingleFileFormats(dibData!);
            Check(history.Add(new ClipboardSnapshot(4,null,new Dictionary<string,byte[]>{{"PNG",png},{"CF_DIB",dib}})),"mixed PNG/DIB fixture admitted");
            Check(ImageDragSource.TryCreate(history.Entries[0],out var mixedData),"mixed formats use one export");
            AssertSingleFileFormats(mixedData!);
            Check(history.Add(new ClipboardSnapshot(3,null,new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes("synthetic text\0")}})),"text fixture admitted");
            Check(!ImageDragSource.TryCreate(history.Entries[0],out _),"text is not exported as fake image");
            var drop=new ImageDropSource();
            Check(drop.QueryContinueDrag(true,1)==0x40101&&drop.QueryContinueDrag(false,0)==0x40100&&drop.QueryContinueDrag(false,1)==0,"drag cancellation and release semantics");
            Console.WriteLine("PASS virtual-image payloads and COM media ownership. No Clipboard, files or live drag operations used.");return 0;
        }
        catch(Exception ex){Console.Error.WriteLine("FAIL "+ex);return 1;}
    }

    private static void TestVirtualFile(IDataObject data,byte[] expected,int width,int height)
    {
        var descriptor=Format("FileGroupDescriptorW",-1,TYMED.TYMED_HGLOBAL);
        Check(data.QueryGetData(ref descriptor)==0,"descriptor advertised");
        data.GetData(ref descriptor,out var descriptorMedium);
        try
        {
            Check(descriptorMedium.tymed==TYMED.TYMED_HGLOBAL,"descriptor medium");
            nint pointer=GlobalLock(descriptorMedium.unionmember);if(pointer==0)throw new Exception("Cannot lock descriptor");
            try
            {
                var bytes=new byte[596];Marshal.Copy(pointer,bytes,0,bytes.Length);
                Check(BinaryPrimitives.ReadUInt32LittleEndian(bytes)==1,"one virtual file");
                Check(BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(72))==expected.Length,"descriptor PNG length");
                string name=Encoding.Unicode.GetString(bytes,76,520).TrimEnd('\0');
                Check(name.StartsWith("Lethen-image-",StringComparison.Ordinal)&&name.EndsWith(".png",StringComparison.Ordinal)&&!name.Contains('\\'),"safe PNG filename");
            }
            finally{GlobalUnlock(descriptorMedium.unionmember);}
        }
        finally{ReleaseStgMedium(ref descriptorMedium);}
        var contents=Format("FileContents",0,TYMED.TYMED_ISTREAM);
        data.GetData(ref contents,out var streamMedium);
        try
        {
            var actual=ReadStream(streamMedium);Check(actual.AsSpan().SequenceEqual(expected),"virtual file stream preserves PNG bytes");AssertDimensions(actual,width,height);
        }
        finally{ReleaseStgMedium(ref streamMedium);}
        data.GetData(ref contents,out var secondStream);
        try{Check(ReadStream(secondStream).AsSpan().SequenceEqual(expected),"independent second stream begins at zero");}
        finally{ReleaseStgMedium(ref secondStream);}
        var globalContents=Format("FileContents",0,TYMED.TYMED_HGLOBAL);
        data.GetData(ref globalContents,out var globalMedium);
        try{Check(ReadGlobal(globalMedium,expected.Length).AsSpan().SequenceEqual(expected),"FileContents HGLOBAL preserves original PNG for legacy/native targets");}
        finally{ReleaseStgMedium(ref globalMedium);}
        var wrongIndex=Format("FileContents",1,TYMED.TYMED_ISTREAM);Check(data.QueryGetData(ref wrongIndex)<0,"invalid file index rejected");
        var wrongMedium=Format("FileContents",0,TYMED.TYMED_GDI);Check(data.QueryGetData(ref wrongMedium)<0,"invalid medium rejected");
        var unknown=Format("Lethen.Synthetic.Unknown",-1,TYMED.TYMED_HGLOBAL);Check(data.QueryGetData(ref unknown)<0,"unknown format rejected");
        AssertSingleFileFormats(data);
        TestChromiumImportRoutes(data,expected);
        var enumeration=data.EnumFormatEtc(DATADIR.DATADIR_GET);var first=new FORMATETC[1];var fetched=new int[1];
        Check(enumeration.Next(1,first,fetched)==0&&fetched[0]==1,"format enumeration");enumeration.Clone(out var clone);
        var a=new FORMATETC[1];var b=new FORMATETC[1];enumeration.Next(1,a,fetched);clone.Next(1,b,fetched);
        Check(a[0].cfFormat==b[0].cfFormat,"enumerator clone position");
    }
    private static void AssertSingleFileFormats(IDataObject data)
    {
        var formats=new FORMATETC[8];var fetched=new int[1];
        data.EnumFormatEtc(DATADIR.DATADIR_GET).Next(formats.Length,formats,fetched);
        var descriptor=Format("FileGroupDescriptorW",-1,TYMED.TYMED_HGLOBAL);
        var contents=Format("FileContents",0,TYMED.TYMED_ISTREAM);
        var ignoreInline=Format("chromium/x-ignore-file-contents",-1,TYMED.TYMED_HGLOBAL);
        Check(fetched[0]==3&&formats[0].cfFormat==descriptor.cfFormat&&formats[1].cfFormat==contents.cfFormat&&formats[2].cfFormat==ignoreInline.cfFormat,"one file identity plus Chromium no-inline-import marker");
        Check(data.QueryGetData(ref ignoreInline)==0,"Chromium inline-image suppression marker available");
        data.GetData(ref ignoreInline,out var markerMedium);
        try{Check(ReadGlobal(markerMedium,1)[0]==0,"compatibility marker contains no image or private data");}
        finally{ReleaseStgMedium(ref markerMedium);}
        foreach(var name in new[]{"PNG","CF_DIB","CF_DIBV5"}){
            var requested=name=="PNG"?Format(name,-1,TYMED.TYMED_HGLOBAL):new FORMATETC{cfFormat=(short)(name=="CF_DIB"?8:17),dwAspect=DVASPECT.DVASPECT_CONTENT,lindex=-1,tymed=TYMED.TYMED_HGLOBAL};
            Check(data.QueryGetData(ref requested)<0,"standalone "+name+" not advertised");
            bool rejected=false;
            try{data.GetData(ref requested,out var unexpected);ReleaseStgMedium(ref unexpected);}catch(COMException){rejected=true;}
            Check(rejected,"standalone "+name+" retrieval rejected");
        }
    }
    private static void TestChromiumImportRoutes(IDataObject data,byte[] expected)
    {
        // This is an explicit bridge model, not an execution of Chromium/Obsidian.
        // OSExchangeDataProviderWin::GetFileContents/HasFileContents consult the marker;
        // GetVirtualFilenames/GetVirtualFilesAsTempFiles leave FileContents accessible.
        // https://chromium.googlesource.com/chromium/src/+/refs/heads/main/ui/base/dragdrop/os_exchange_data_provider_win.cc
        var marker=Format("chromium/x-ignore-file-contents",-1,TYMED.TYMED_HGLOBAL);
        Check(CountBridgeImports(new WithoutChromiumMarker(data,marker.cfFormat),expected)==2,"unmarked bridge model exposes virtual file and inline image import paths");
        Check(CountBridgeImports(data,expected)==1,"marked bridge model retains one virtual-file import and suppresses inline duplicate");
    }
    private static int CountBridgeImports(IDataObject data,byte[] expected)
    {
        var descriptor=Format("FileGroupDescriptorW",-1,TYMED.TYMED_HGLOBAL);
        var contents=Format("FileContents",0,TYMED.TYMED_HGLOBAL);
        var marker=Format("chromium/x-ignore-file-contents",-1,TYMED.TYMED_HGLOBAL);
        int imports=0;
        if(data.QueryGetData(ref marker)<0&&data.QueryGetData(ref contents)==0){
            data.GetData(ref contents,out var inline);
            try{if(ReadGlobal(inline,expected.Length).AsSpan().SequenceEqual(expected))imports++;}
            finally{ReleaseStgMedium(ref inline);}
        }
        if(data.QueryGetData(ref descriptor)==0){
            data.GetData(ref descriptor,out var metadata);
            int count;
            try{count=BinaryPrimitives.ReadInt32LittleEndian(ReadGlobal(metadata,4));}
            finally{ReleaseStgMedium(ref metadata);}
            if(count!=1)throw new Exception("Bridge expected a single virtual file");
            contents.tymed=TYMED.TYMED_ISTREAM;
            data.GetData(ref contents,out var file);
            try{if(ReadStream(file).AsSpan().SequenceEqual(expected))imports++;}
            finally{ReleaseStgMedium(ref file);}
        }
        return imports;
    }
    [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
    public sealed class WithoutChromiumMarker(IDataObject original,short marker):IDataObject
    {
        private const int MissingFormat=unchecked((int)0x80040064);
        public int QueryGetData(ref FORMATETC format)=>format.cfFormat==marker?MissingFormat:original.QueryGetData(ref format);
        public void GetData(ref FORMATETC format,out STGMEDIUM medium){if(format.cfFormat==marker)throw new COMException("Marker intentionally absent in pre-fix fixture",MissingFormat);original.GetData(ref format,out medium);}
        public void GetDataHere(ref FORMATETC format,ref STGMEDIUM medium)=>original.GetDataHere(ref format,ref medium);
        public int GetCanonicalFormatEtc(ref FORMATETC input,out FORMATETC output)=>original.GetCanonicalFormatEtc(ref input,out output);
        public void SetData(ref FORMATETC format,ref STGMEDIUM medium,bool release)=>original.SetData(ref format,ref medium,release);
        public IEnumFORMATETC EnumFormatEtc(DATADIR direction){
            var buffer=new FORMATETC[8];var count=new int[1];original.EnumFormatEtc(direction).Next(buffer.Length,buffer,count);
            return new FormatEnumerator(buffer.Take(count[0]).Where(f=>f.cfFormat!=marker).ToArray());
        }
        public int DAdvise(ref FORMATETC format,ADVF flags,IAdviseSink sink,out int connection)=>original.DAdvise(ref format,flags,sink,out connection);
        public void DUnadvise(int connection)=>original.DUnadvise(connection);
        public int EnumDAdvise(out IEnumSTATDATA enumAdvise){int result=original.EnumDAdvise(out var value);enumAdvise=value!;return result;}
    }
    private static int RunInteractiveSource()
    {
        using var history=new MemoryHistoryStore();
        history.Add(new(1,null,new Dictionary<string,byte[]>{{"PNG",MakePng(640,480)}}));
        if(!ImageDragSource.TryCreate(history.Entries.Single(),out var marked)||marked is null)throw new Exception("Cannot create synthetic source");
        var marker=Format("chromium/x-ignore-file-contents",-1,TYMED.TYMED_HGLOBAL);
        IDataObject unmarked=new WithoutChromiumMarker(marked,marker.cfFormat);
        var application=new System.Windows.Application();
        var panel=new System.Windows.Controls.StackPanel{Margin=new System.Windows.Thickness(20)};
        panel.Children.Add(new System.Windows.Controls.TextBlock{Text="Synthetic image 640 × 480. Drag either block to the local browser test page. Clipboard watcher is absent.",TextWrapping=System.Windows.TextWrapping.Wrap,Margin=new System.Windows.Thickness(0,0,0,12)});
        AddDragBlock("BEFORE: unmarked virtual PNG",unmarked);
        AddDragBlock("AFTER: marked virtual PNG",marked);
        var window=new System.Windows.Window{Title="Lethen synthetic drag source",Width=480,Height=300,Left=80,Top=180,Content=panel,Topmost=false};
        var timeout=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMinutes(10)};
        timeout.Tick+=(_,_)=>{timeout.Stop();window.Close();};timeout.Start();
        Console.WriteLine("Synthetic native drag source open; no Clipboard APIs or user files.");
        return application.Run(window);

        void AddDragBlock(string label,IDataObject data)
        {
            var block=new System.Windows.Controls.Border{Padding=new System.Windows.Thickness(14),Margin=new System.Windows.Thickness(0,6,0,6),Background=System.Windows.Media.Brushes.LightSteelBlue,Child=new System.Windows.Controls.TextBlock{Text=label}};
            bool armed=false;System.Windows.Point start=default;
            block.MouseLeftButtonDown+=(_,e)=>{armed=true;start=e.GetPosition(block);};
            block.MouseMove+=(_,e)=>{
                if(!armed||e.LeftButton!=System.Windows.Input.MouseButtonState.Pressed)return;
                var point=e.GetPosition(block);
                if(Math.Abs(point.X-start.X)<System.Windows.SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(point.Y-start.Y)<System.Windows.SystemParameters.MinimumVerticalDragDistance)return;
                armed=false;Console.WriteLine(label+": copied="+ImageDragSource.DoDragDrop(data));e.Handled=true;
            };
            block.MouseLeftButtonUp+=(_,_)=>armed=false;
            panel.Children.Add(block);
        }
    }
    private static byte[] ReadGlobal(STGMEDIUM medium,int length)
    {
        Check(medium.tymed==TYMED.TYMED_HGLOBAL,"requested HGLOBAL medium returned");
        nint pointer=GlobalLock(medium.unionmember);if(pointer==0)throw new Exception("Cannot lock HGLOBAL");
        try{var bytes=new byte[length];Marshal.Copy(pointer,bytes,0,length);return bytes;}
        finally{GlobalUnlock(medium.unionmember);}
    }
    private static byte[] ReadStream(STGMEDIUM medium)
    {
        Check(medium.tymed==TYMED.TYMED_ISTREAM,"FileContents uses IStream");
        var stream=(IStream)Marshal.GetObjectForIUnknown(medium.unionmember);
        nint read=Marshal.AllocHGlobal(4);
        try
        {
            stream.Stat(out var stats,1);if(stats.cbSize>ClipboardPayloadValidator.MaximumBytes)throw new Exception("Oversized stream");
            var bytes=new byte[checked((int)stats.cbSize)];stream.Read(bytes,bytes.Length,read);
            Check(Marshal.ReadInt32(read)==bytes.Length,"complete stream read");return bytes;
        }
        finally{Marshal.FreeHGlobal(read);if(Marshal.IsComObject(stream))Marshal.ReleaseComObject(stream);}
    }
    private static byte[] MakePng(int width,int height)
    {
        var bitmap=BitmapSource.Create(width,height,96,96,PixelFormats.Bgr32,null,new byte[width*height*4],width*4);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var memory=new MemoryStream();encoder.Save(memory);return memory.ToArray();
    }
    private static void AssertDimensions(byte[] png,int width,int height)
    {
        using var memory=new MemoryStream(png,false);var bitmap=BitmapDecoder.Create(memory,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnLoad).Frames[0];
        Check(bitmap.PixelWidth==width&&bitmap.PixelHeight==height,"original dimensions (not thumbnail)");
    }
    private static FORMATETC Format(string name,int index,TYMED medium)=>new(){cfFormat=unchecked((short)RegisterClipboardFormat(name)),dwAspect=DVASPECT.DVASPECT_CONTENT,lindex=index,tymed=medium,ptd=0};
    private static void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+label);}
    [DllImport("user32.dll",EntryPoint="RegisterClipboardFormatW",CharSet=CharSet.Unicode)]private static extern uint RegisterClipboardFormat(string name);
    [DllImport("kernel32.dll")]private static extern nint GlobalLock(nint memory);
    [DllImport("kernel32.dll")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool GlobalUnlock(nint memory);
    [DllImport("ole32.dll")]private static extern void ReleaseStgMedium(ref STGMEDIUM medium);
}
