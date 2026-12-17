using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using Lethen.App;
using Lethen.App.Services;
using Lethen.App.Views;

internal static partial class Program
{
    private static async Task CheckReview172(App app)
    {
        const BindingFlags hidden=BindingFlags.NonPublic|BindingFlags.Instance;
        var directory=Environment.GetEnvironmentVariable("LETHEN_DESIGN_REVIEW_DIRECTORY")!;
        System.IO.Directory.CreateDirectory(directory);
        void Capture(Window window,string name)
        {
            window.UpdateLayout();var image=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);image.Render(window);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));using var file=System.IO.File.Create(System.IO.Path.Combine(directory,name+".png"));encoder.Save(file);
        }
        var original=app.Settings;
        if(!app.ApplySettings(original with{HotkeyModifiers=7,HotkeyKey=0x79,Theme="Dark",Accent="#23CE6B",Language="ru"},out var initialError))throw new Exception(initialError);
        app.ShowLibrary();await Task.Delay(150);var library=app.Windows.OfType<LibraryWindow>().Single();
        if(library.Background is not DrawingBrush{IsFrozen:true} dither)throw new Exception("Dithered opaque backdrop missing");
        var drawing=(DrawingGroup)dither.Drawing;var image=(BitmapSource)((ImageDrawing)drawing.Children[1]).ImageSource;
        var pixels=new byte[image.PixelWidth*image.PixelHeight*4];image.CopyPixels(pixels,image.PixelWidth*4,0);
        if(Enumerable.Range(0,pixels.Length/4).Any(i=>pixels[i*4+3]!=255))throw new Exception("Transparent backdrop pixels");
        // A formerly uniform band should contain neighbouring quantisation levels across rows.
        int x=image.PixelWidth/2;var shades=Enumerable.Range(0,Math.Min(100,image.PixelHeight)).Select(y=>BitConverter.ToUInt32(pixels,(y*image.PixelWidth+x)*4)).Distinct().Count();
        if(shades<2)throw new Exception("Backdrop rounding still produces solid bands");
        Capture(library,"library-green");
        app.ShowSettings();await Task.Delay(100);var settings=app.Windows.OfType<SettingsWindow>().Single();
        var navigation=Visuals<Button>(settings).Where(b=>b.Tag is string s && s is "general" or "history" or "modules" or "about").ToArray();
        if(navigation.Length!=4||navigation.Any(b=>Visuals<System.Windows.Shapes.Path>(b).Count()!=1))throw new Exception("Settings navigation icons missing");
        foreach(var button in navigation)
        {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Task.Delay(15);
            if(!(bool)button.GetValue(Selector.IsSelectedProperty)||navigation.Count(b=>(bool)b.GetValue(Selector.IsSelectedProperty))!=1)throw new Exception("Navigation selection mismatch");
            if(!Equals(button.Foreground,app.Resources["Accent"]))throw new Exception("Navigation accent missing");
        }
        navigation.Single(b=>Equals(b.Tag,"general")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Capture(settings,"settings");settings.Close();
        var shell=typeof(App).GetField("_shell",hidden)!.GetValue(app)!;var iconField=shell.GetType().GetField("_icon",hidden)!;
        foreach(var color in new[]{"#FF0A3D","#23CE6B","#60CDFF"})
        {
            if(!app.ApplySettings(app.Settings with{Theme="Dark",Accent=color,Language="ru"},out var error))throw new Exception("ApplySettings failed: "+error);await Task.Delay(30);
            nint current=(nint)iconField.GetValue(shell)!;
            if(current==0)throw new Exception("Native notification icon missing");
            var tray=Imaging.CreateBitmapSourceFromHIcon(current,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
            var format=new FormatConvertedBitmap(tray,PixelFormats.Bgra32,null,0);var bytes=new byte[format.PixelWidth*format.PixelHeight*4];format.CopyPixels(bytes,format.PixelWidth*4,0);
            var expected=(Color)ColorConverter.ConvertFromString(color);bool colored=false;
            for(int i=0;i<bytes.Length;i+=4)if(bytes[i+3]>240&&Math.Abs(bytes[i]-expected.B)<=2&&Math.Abs(bytes[i+1]-expected.G)<=2&&Math.Abs(bytes[i+2]-expected.R)<=2)colored=true;
            if(!colored)throw new Exception("Native notification icon pixels did not change to accent: "+color+" actual="+string.Join(",",Enumerable.Range(0,bytes.Length/4).Select(i=>BitConverter.ToUInt32(bytes,i*4).ToString("X8")).GroupBy(s=>s).OrderByDescending(g=>g.Count()).Take(5).Select(g=>g.Key+":"+g.Count()))+" configured="+app.Settings.Accent);
            var handle=new WindowInteropHelper(library).Handle;
            if(VoiceHitTest(handle,0x7f,1,0)==0)throw new Exception("Window native icon missing");
            if(!ReferenceEquals(library,app.Windows.OfType<LibraryWindow>().Single()))throw new Exception("Accent restarted the window");
        }
        app.ApplySettings(app.Settings with{Theme="Dark",Accent="#FF0A3D",Language="ru"},out _);
        var voice=new VoiceWindow(app.Settings,app.VoiceModule,app.Text,_=>Task.FromResult(true),_=>true);voice.Show();ThemeService.ApplyWindow(voice);await Task.Delay(120);
        var voiceType=typeof(VoiceWindow);voiceType.GetMethod("ShowRecordingState",hidden)!.Invoke(voice,null);
        var chrome=WindowChrome.GetWindowChrome(voice);
        if(voice.ResizeMode!=ResizeMode.NoResize||chrome.ResizeBorderThickness!=new Thickness(0)||chrome.CornerRadius!=new CornerRadius(0))throw new Exception("Recording resize or conflicting chrome radius");
        var hwnd=new WindowInteropHelper(voice).Handle;
        GetDwm172(hwnd,33,out int corner,sizeof(int));int noBorder=unchecked((int)0xFFFFFFFE);
        if(corner!=1||SetDwm172(hwnd,34,ref noBorder,sizeof(int))!=0)throw new Exception("DWM rejected custom corner/border settings");
        var close=Visuals<Button>(voice).Single(b=>Equals(b.ToolTip,app.Text["CloseWindow"]));if(close.Style!=app.Resources["QuickCloseButton"])throw new Exception("Voice close lacks rounded red caption hover");
        Capture(voice,"voice-recording");CaptureNative172(voice,directory,"voice-recording-native");
        voiceType.GetMethod("ShowReview",hidden)!.Invoke(voice,["Искусственный текст для проверки окна результата."]);await Task.Delay(120);
        if(voice.ResizeMode!=ResizeMode.CanResize||WindowChrome.GetWindowChrome(voice).ResizeBorderThickness.Left<4)throw new Exception("Result resizing lost");
        Capture(voice,"voice-result");CaptureNative172(voice,directory,"voice-result-native");voice.Close();
        await CheckVoiceReview(app);
        Console.WriteLine("PASS review172: opaque spatial dithering, settings icon navigation, live native tray colour pixels/window icon without restarting, fixed recording/resizable result, single native corner owner and red close style; screenshots="+directory);
    }
    [DllImport("dwmapi.dll",EntryPoint="DwmSetWindowAttribute")]private static extern int SetDwm172(nint window,uint attribute,ref int value,int size);
    [DllImport("dwmapi.dll",EntryPoint="DwmGetWindowAttribute")]private static extern int GetDwm172(nint window,uint attribute,out int value,int size);

    private static void CaptureNative172(Window window,string directory,string name)
    {
        var hwnd=new WindowInteropHelper(window).Handle;
        GetRect172(hwnd,out var rect);int width=rect.Right-rect.Left,height=rect.Bottom-rect.Top;
        nint dc=CreateDC172(0),bitmap=0,old=0;
        try
        {
            var info=new BitmapHeader172{Size=40,Width=width,Height=-height,Planes=1,BitCount=32};
            bitmap=CreateDib172(dc,ref info,0,out _,0,0);if(bitmap==0)throw new Exception("Native capture allocation failed");
            old=Select172(dc,bitmap);
            if(!Print172(hwnd,dc,2))throw new Exception("Native window capture failed");
            var source=Imaging.CreateBitmapSourceFromHBitmap(bitmap,0,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(source));using var file=System.IO.File.Create(System.IO.Path.Combine(directory,name+".png"));encoder.Save(file);
        }
        finally {if(old!=0)Select172(dc,old);if(bitmap!=0)Delete172(bitmap);if(dc!=0)DeleteDC172(dc);}
    }
    [StructLayout(LayoutKind.Sequential)]private struct Rect172{public int Left,Top,Right,Bottom;}
    [StructLayout(LayoutKind.Sequential)]private struct BitmapHeader172{public uint Size;public int Width,Height;public ushort Planes,BitCount;public uint Compression,SizeImage;public int XPels,YPels;public uint ColorsUsed,ColorsImportant;}
    [DllImport("user32.dll",EntryPoint="GetWindowRect")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool GetRect172(nint window,out Rect172 rect);
    [DllImport("user32.dll",EntryPoint="PrintWindow")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool Print172(nint window,nint dc,uint flags);
    [DllImport("gdi32.dll",EntryPoint="CreateCompatibleDC")]private static extern nint CreateDC172(nint dc);
    [DllImport("gdi32.dll",EntryPoint="CreateDIBSection")]private static extern nint CreateDib172(nint dc,ref BitmapHeader172 info,uint usage,out nint bits,nint section,uint offset);
    [DllImport("gdi32.dll",EntryPoint="SelectObject")]private static extern nint Select172(nint dc,nint bitmap);
    [DllImport("gdi32.dll",EntryPoint="DeleteObject")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool Delete172(nint bitmap);
    [DllImport("gdi32.dll",EntryPoint="DeleteDC")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool DeleteDC172(nint dc);
}
