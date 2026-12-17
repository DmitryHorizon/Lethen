using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows.Media.Imaging;
using Lethen.Core;

namespace Lethen.Windows;

/// <summary>Exports an existing memory image as a virtual PNG file. No Clipboard or temporary-file APIs.</summary>
public static class ImageDragSource
{
    public static bool TryCreate(HistoryEntry entry,out IDataObject? data)
    {
        ArgumentNullException.ThrowIfNull(entry);
        data=null;
        try
        {
            var formats=entry.Formats;
            foreach(string format in new[]{"PNG","CF_DIBV5","CF_DIB"})
            {
                if(!formats.TryGetValue(format,out var raw))continue;
                if(!ClipboardPayloadValidator.TryImage(format,raw,out _,out _))continue;
                byte[] png=format=="PNG"?raw:EncodeDib(raw);
                if(png.Length is 0 or >ClipboardPayloadValidator.MaximumBytes)return false;
                data=new VirtualImageDataObject(png,$"Lethen-image-{entry.Id:N}.png");
                return true;
            }
        }
        catch(Exception ex)when(ex is ArgumentException or IOException or InvalidOperationException or NotSupportedException or ExternalException or OverflowException){}
        return false;
    }

    /// <summary>Call on the application's STA after a drag gesture. Only Copy is permitted.</summary>
    public static bool DoDragDrop(IDataObject data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if(Thread.CurrentThread.GetApartmentState()!=ApartmentState.STA)throw new InvalidOperationException("Drag requires an STA thread.");
        int initialized=OleInitialize(0);
        if(initialized<0)Marshal.ThrowExceptionForHR(initialized);
        try
        {
            var source=new ImageDropSource();
            int result=NativeDoDragDrop(data,source,1,out uint effect);
            GC.KeepAlive(source);GC.KeepAlive(data);
            if(result<0)Marshal.ThrowExceptionForHR(result);
            return result==0x00040100 && (effect&1)!=0;
        }
        finally{OleUninitialize();}
    }

    private static byte[] EncodeDib(byte[] dib)
    {
        // Header validation already completed before this method. Preserve original pixel dimensions.
        int header=BinaryPrimitives.ReadInt32LittleEndian(dib);
        int bits=BinaryPrimitives.ReadUInt16LittleEndian(dib.AsSpan(14));
        uint compression=BinaryPrimitives.ReadUInt32LittleEndian(dib.AsSpan(16));
        uint colors=BinaryPrimitives.ReadUInt32LittleEndian(dib.AsSpan(32));
        long palette=colors!=0?colors:bits<=8?1L<<bits:0;
        int offset=checked((int)(header+(header==40&&compression==3?12:0)+palette*4));
        var bmp=new byte[dib.Length+14];bmp[0]=(byte)'B';bmp[1]=(byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(2),bmp.Length);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(10),offset+14);dib.CopyTo(bmp,14);
        using var input=new MemoryStream(bmp,false);
        var decoder=BitmapDecoder.Create(input,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnLoad);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(decoder.Frames[0]));
        using var output=new BoundedPngStream();encoder.Save(output);return output.ToArray();
    }
    private sealed class BoundedPngStream:MemoryStream
    {
        private static void Check(long size){if(size>ClipboardPayloadValidator.MaximumBytes)throw new InvalidDataException("Export image exceeds the bounded payload budget.");}
        public override void Write(byte[] buffer,int offset,int count){Check(Position+count);base.Write(buffer,offset,count);}
        public override void Write(ReadOnlySpan<byte> buffer){Check(Position+buffer.Length);base.Write(buffer);}
        public override void WriteByte(byte value){Check(Position+1);base.WriteByte(value);}
        public override void SetLength(long value){Check(value);base.SetLength(value);}
    }
    [DllImport("ole32.dll")]private static extern int OleInitialize(nint reserved);
    [DllImport("ole32.dll")]private static extern void OleUninitialize();
    [DllImport("ole32.dll",EntryPoint="DoDragDrop",PreserveSig=true)]private static extern int NativeDoDragDrop([MarshalAs(UnmanagedType.Interface)]IDataObject data,[MarshalAs(UnmanagedType.Interface)]IImageDropSource source,uint effects,out uint performed);
}

[ComVisible(true),Guid("00000121-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IImageDropSource
{
    [PreserveSig]int QueryContinueDrag([MarshalAs(UnmanagedType.Bool)]bool escapePressed,uint keyState);
    [PreserveSig]int GiveFeedback(uint effect);
}
[ComVisible(true),ClassInterface(ClassInterfaceType.None)]
public sealed class ImageDropSource:IImageDropSource
{
    public int QueryContinueDrag(bool escapePressed,uint keyState)=>escapePressed?0x00040101:(keyState&1)==0?0x00040100:0;
    public int GiveFeedback(uint effect)=>0x00040102;
}

/// <summary>OLE data object: exactly one virtual PNG file. Recipients own each returned STGMEDIUM.</summary>
[ComVisible(true),ClassInterface(ClassInterfaceType.None)]
public sealed class VirtualImageDataObject:IDataObject
{
    private const int DvFormat=unchecked((int)0x80040064),DvTymed=unchecked((int)0x80040069),DvIndex=unchecked((int)0x80040068),DvAspect=unchecked((int)0x8004006B),NotImplemented=unchecked((int)0x80004001),NoAdvise=unchecked((int)0x80040003);
    private readonly byte[] _png,_descriptor;
    private readonly short _descriptorFormat,_contentsFormat,_ignoreChromiumFileContentsFormat;
    private static readonly byte[] EmptyCompatibilityMarker=[0];
    private readonly FORMATETC[] _formats;
    public VirtualImageDataObject(byte[] png,string filename)
    {
        ArgumentNullException.ThrowIfNull(png);
        if(png.Length is 0 or >ClipboardPayloadValidator.MaximumBytes)throw new ArgumentOutOfRangeException(nameof(png));
        if(string.IsNullOrWhiteSpace(filename)||filename.Length>259||filename.IndexOfAny(['\\','/',':','\0'])>=0)throw new ArgumentException("Invalid virtual filename.",nameof(filename));
        _png=(byte[])png.Clone();
        _descriptor=BuildDescriptor(filename,(uint)_png.Length);
        _descriptorFormat=Register("FileGroupDescriptorW");_contentsFormat=Register("FileContents");
        _ignoreChromiumFileContentsFormat=Register("chromium/x-ignore-file-contents");
        // A second image representation can be imported independently by a drop target.
        // Keep a single file identity; do not also advertise standalone PNG/DIB data.
        // Chromium distinguishes a virtual file from a synthesized inline file_contents image.
        // Suppress only that secondary import path; FileContents must remain readable for the
        // virtual-file path and native targets. Chromium's marker contract is presence-only:
        // https://chromium.googlesource.com/chromium/src/+/refs/heads/main/ui/base/dragdrop/os_exchange_data_provider_win.cc
        // See GetFileContents(), HasFileContents(), and GetVirtualFilenames().
        _formats=[Format(_descriptorFormat,-1,TYMED.TYMED_HGLOBAL),Format(_contentsFormat,0,TYMED.TYMED_ISTREAM|TYMED.TYMED_HGLOBAL),Format(_ignoreChromiumFileContentsFormat,-1,TYMED.TYMED_HGLOBAL)];
    }
    public void GetData(ref FORMATETC format,out STGMEDIUM medium)
    {
        medium=default;int result=QueryGetData(ref format);if(result<0)Marshal.ThrowExceptionForHR(result);
        var bytes=format.cfFormat==_descriptorFormat?_descriptor:format.cfFormat==_ignoreChromiumFileContentsFormat?EmptyCompatibilityMarker:_png;
        if((format.tymed&TYMED.TYMED_ISTREAM)!=0&&format.cfFormat==_contentsFormat)
        {
            int created=CreateStreamOnHGlobal(0,true,out IStream stream);if(created<0)Marshal.ThrowExceptionForHR(created);
            try
            {
                stream.Write(bytes,bytes.Length,0);stream.Seek(0,0,0);
                medium.unionmember=Marshal.GetComInterfaceForObject(stream,typeof(IStream));medium.tymed=TYMED.TYMED_ISTREAM;
            }
            finally{if(Marshal.IsComObject(stream))Marshal.ReleaseComObject(stream);}
        }
        else
        {
            nint handle=GlobalAlloc(0x42,(nuint)bytes.Length);if(handle==0)throw new OutOfMemoryException();
            nint pointer=GlobalLock(handle);
            if(pointer==0){GlobalFree(handle);throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());}
            try{Marshal.Copy(bytes,0,pointer,bytes.Length);}catch{GlobalUnlock(handle);GlobalFree(handle);throw;}
            GlobalUnlock(handle);medium.tymed=TYMED.TYMED_HGLOBAL;medium.unionmember=handle;
        }
        medium.pUnkForRelease=null;
    }
    public int QueryGetData(ref FORMATETC format)
    {
        if(format.dwAspect!=DVASPECT.DVASPECT_CONTENT)return DvAspect;
        if(format.ptd!=0)return DvFormat;
        FORMATETC? supported=null;
        foreach(var candidate in _formats)if(candidate.cfFormat==format.cfFormat){supported=candidate;break;}
        if(supported is null)return DvFormat;
        if(format.lindex!=supported.Value.lindex)return DvIndex;
        return (format.tymed&supported.Value.tymed)==0?DvTymed:0;
    }
    public void GetDataHere(ref FORMATETC format,ref STGMEDIUM medium)=>Marshal.ThrowExceptionForHR(NotImplemented);
    public int GetCanonicalFormatEtc(ref FORMATETC input,out FORMATETC output){output=input;output.ptd=0;return 0x00040130;}
    public void SetData(ref FORMATETC format,ref STGMEDIUM medium,bool release)=>Marshal.ThrowExceptionForHR(NotImplemented);
    public IEnumFORMATETC EnumFormatEtc(DATADIR direction){if(direction!=DATADIR.DATADIR_GET)Marshal.ThrowExceptionForHR(NotImplemented);return new FormatEnumerator(_formats);}
    public int DAdvise(ref FORMATETC format,ADVF flags,IAdviseSink sink,out int connection){connection=0;return NoAdvise;}
    public void DUnadvise(int connection)=>Marshal.ThrowExceptionForHR(NoAdvise);
    public int EnumDAdvise(out IEnumSTATDATA enumAdvise){enumAdvise=null!;return NoAdvise;}
    private static FORMATETC Format(short id,int index,TYMED medium)=>new(){cfFormat=id,dwAspect=DVASPECT.DVASPECT_CONTENT,lindex=index,tymed=medium,ptd=0};
    private static short Register(string name){uint id=RegisterClipboardFormat(name);if(id==0)throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());return unchecked((short)id);}
    private static byte[] BuildDescriptor(string filename,uint length)
    {
        var bytes=new byte[4+592];BinaryPrimitives.WriteUInt32LittleEndian(bytes,1);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4),0x80000044);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(40),0x80); // FILE_ATTRIBUTE_NORMAL
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(68),0);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(72),length);
        Encoding.Unicode.GetBytes(filename).CopyTo(bytes,76);return bytes;
    }
    [DllImport("user32.dll",EntryPoint="RegisterClipboardFormatW",CharSet=CharSet.Unicode,SetLastError=true)]private static extern uint RegisterClipboardFormat(string name);
    [DllImport("ole32.dll",PreserveSig=true)]private static extern int CreateStreamOnHGlobal(nint memory,[MarshalAs(UnmanagedType.Bool)]bool deleteOnRelease,out IStream stream);
    [DllImport("kernel32.dll",SetLastError=true)]private static extern nint GlobalAlloc(uint flags,nuint bytes);
    [DllImport("kernel32.dll",SetLastError=true)]private static extern nint GlobalLock(nint memory);
    [DllImport("kernel32.dll")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool GlobalUnlock(nint memory);
    [DllImport("kernel32.dll")]private static extern nint GlobalFree(nint memory);
}

[ComVisible(true),ClassInterface(ClassInterfaceType.None)]
public sealed class FormatEnumerator:IEnumFORMATETC
{
    private readonly FORMATETC[] _formats;private int _index;
    public FormatEnumerator(FORMATETC[] formats,int index=0){_formats=(FORMATETC[])formats.Clone();_index=index;}
    public int Next(int count,FORMATETC[] values,int[]? fetched)
    {
        if(count<0||values.Length<count||fetched is null&&count!=1)return unchecked((int)0x80070057);
        int taken=Math.Min(count,_formats.Length-_index);Array.Copy(_formats,_index,values,0,taken);_index+=taken;
        if(fetched is {Length:>0})fetched[0]=taken;return taken==count?0:1;
    }
    public int Skip(int count){if(count<0)return unchecked((int)0x80070057);int taken=Math.Min(count,_formats.Length-_index);_index+=taken;return taken==count?0:1;}
    public int Reset(){_index=0;return 0;}
    public void Clone(out IEnumFORMATETC clone)=>clone=new FormatEnumerator(_formats,_index);
}
