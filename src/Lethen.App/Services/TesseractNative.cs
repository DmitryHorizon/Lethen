using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace Lethen.App.Services;

internal static class TesseractNative
{
    private static string? _root;
    private static nint _leptonica,_tesseract;
    public static bool IsLoaded(string root)=>string.Equals(_root,root,StringComparison.OrdinalIgnoreCase);
    private static T Export<T>(string name) where T:Delegate=>Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(_tesseract,name));
    internal static string Recognize(string root,OcrPixels image,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(_root is not null&&!string.Equals(_root,root,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("OcrNativeUnavailable");
        if(_root is null)
        {
            // Search only the verified module directory and Windows System32, never PATH/CWD.
            _leptonica=LoadLibraryEx(System.IO.Path.Combine(root,"leptonica-1.87.0.dll"),0,0x1100);
            if(_leptonica==0)throw new Win32Exception("OcrNativeUnavailable");
            _tesseract=LoadLibraryEx(System.IO.Path.Combine(root,"tesseract55.dll"),0,0x1100);
            if(_tesseract==0){NativeLibrary.Free(_leptonica);_leptonica=0;throw new Win32Exception("OcrNativeUnavailable");}
            _root=root;
        }
        nint api=0,monitor=0,text=0,scaled=0;GCHandle pixels=default;
        Cancel cancel=(_,_)=>token.IsCancellationRequested;
        var delete=Export<Release>("TessBaseAPIDelete");var deleteMonitor=Export<Release>("TessMonitorDelete");var deleteText=Export<Release>("TessDeleteText");
        try
        {
            api=Export<Create>("TessBaseAPICreate")();if(api==0)throw new InvalidOperationException("OcrFailed");
            Export<Variable>("TessBaseAPISetVariable")(api,"debug_file","NUL");
            if(Export<Init>("TessBaseAPIInit3")(api,root,"eng+rus")!=0)throw new InvalidOperationException("OcrNativeUnavailable");
            token.ThrowIfCancellationRequested();
            Export<IntSetting>("TessBaseAPISetPageSegMode")(api,3);
            pixels=GCHandle.Alloc(image.Rgb,GCHandleType.Pinned);
            Export<SetImage>("TessBaseAPISetImage")(api,pixels.AddrOfPinnedObject(),image.Width,image.Height,3,image.Width*3);
            int resolution=150;
            if((long)image.Width*image.Height<=3_000_000&&image.Width<=4000&&image.Height<=3000)
            {
                var original=Export<GetText>("TessBaseAPIGetInputImage")(api);
                var scale=Marshal.GetDelegateForFunctionPointer<ScalePix>(NativeLibrary.GetExport(_leptonica,"pixScale"));scaled=scale(original,2,2);
                if(scaled!=0){Export<SetPix>("TessBaseAPISetImage2")(api,scaled);resolution=300;}
            }
            Export<IntSetting>("TessBaseAPISetSourceResolution")(api,resolution);
            monitor=Export<Create>("TessMonitorCreate")();if(monitor==0)throw new InvalidOperationException("OcrFailed");
            Export<SetCancel>("TessMonitorSetCancelFunc")(monitor,cancel);Export<IntSetting>("TessMonitorSetDeadlineMSecs")(monitor,20000);
            int status=Export<RecognizeCall>("TessBaseAPIRecognize")(api,monitor);token.ThrowIfCancellationRequested();
            if(status!=0)throw new InvalidOperationException("OcrFailed");
            text=Export<GetText>("TessBaseAPIGetUTF8Text")(api);if(text==0)return "";
            int length=0;while(length<2_000_000&&Marshal.ReadByte(text,length)!=0)length++;
            if(length==2_000_000)throw new InvalidOperationException("OcrFailed");
            byte[] bytes=new byte[length];Marshal.Copy(text,bytes,0,length);
            return Encoding.UTF8.GetString(bytes).Replace("\r\n","\n").Trim();
        }
        finally
        {
            if(text!=0)deleteText(text);if(api!=0)delete(api);if(monitor!=0)deleteMonitor(monitor);
            if(scaled!=0)Marshal.GetDelegateForFunctionPointer<DestroyPix>(NativeLibrary.GetExport(_leptonica,"pixDestroy"))(ref scaled);
            if(pixels.IsAllocated)pixels.Free();GC.KeepAlive(cancel);
        }
    }
    [DllImport("kernel32.dll",EntryPoint="LoadLibraryExW",CharSet=CharSet.Unicode,SetLastError=true)]private static extern nint LoadLibraryEx(string path,nint file,uint flags);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]private delegate nint Create();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]private delegate void Release(nint value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]private delegate int Init(nint api,[MarshalAs(UnmanagedType.LPUTF8Str)]string path,[MarshalAs(UnmanagedType.LPUTF8Str)]string languages);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]private delegate int Variable(nint api,[MarshalAs(UnmanagedType.LPUTF8Str)]string name,[MarshalAs(UnmanagedType.LPUTF8Str)]string value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]private delegate void IntSetting(nint api,int value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]private delegate void SetImage(nint api,nint bytes,int width,int height,int channels,int stride);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]private delegate nint ScalePix(nint image,float x,float y);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]private delegate void SetPix(nint api,nint image);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]private delegate void DestroyPix(ref nint image);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]private delegate int RecognizeCall(nint api,nint monitor);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]private delegate nint GetText(nint api);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)][return:MarshalAs(UnmanagedType.I1)]private delegate bool Cancel(nint state,int words);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]private delegate void SetCancel(nint monitor,Cancel cancel);
}



