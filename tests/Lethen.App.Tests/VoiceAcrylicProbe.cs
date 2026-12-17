using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Lethen.App;
using Lethen.App.Services;
using Lethen.App.Views;
internal static partial class Program
{
    [DllImport("user32.dll")]private static extern nint GetDC(nint window);
    [DllImport("user32.dll")]private static extern int ReleaseDC(nint window,nint dc);
    [DllImport("gdi32.dll")]private static extern uint GetPixel(nint dc,int x,int y);
    [DllImport("user32.dll")]private static extern nint GetForegroundWindow();
    private static async Task ProbeVoiceAcrylic(App app)
    {
        if(!app.ApplySettings(app.Settings with{HotkeyModifiers=7,HotkeyKey=0x85,Theme="Dark",WindowMaterial="Acrylic"},out var error))throw new Exception(error);
        var stage=new Window{Width=800,Height=600,Left=50,Top=50,Background=Brushes.Red,Title="Lethen synthetic material measurement"};stage.Show();stage.Activate();
        var voice=new VoiceWindow(app.Settings,app.VoiceModule,app.Text,_=>Task.FromResult(true),_=>true){Left=120,Top=130};
        voice.Show();ThemeService.ApplyWindow(voice);
        typeof(VoiceWindow).GetMethod("ShowRecordingState",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(voice,null);
        async Task<uint> Sample(Brush color){stage.Background=color;await Task.Delay(350);var point=voice.PointToScreen(new Point(18,145));var dc=GetDC(0);try{return GetPixel(dc,(int)point.X,(int)point.Y);}finally{ReleaseDC(0,dc);}}
        try
        {
            var foreground=GetForegroundWindow();
            var red=await Sample(Brushes.Red);var green=await Sample(Brushes.Lime);
            var handle=new WindowInteropHelper(voice).Handle;
            if(voice.IsActive||GetForegroundWindow()!=foreground||ThemeService.IsAcrylicActive(voice)||red!=green)throw new Exception("Recording must preserve foreground and remain opaque");
            var origin=voice.BackdropSurface.PointToScreen(new Point(0,0));
            var dpi=VisualTreeHelper.GetDpi(voice.BackdropSurface);
            var cornerColors=new HashSet<uint>();
            var dc=GetDC(0);
            try
            {
                for(int y=0;y<Math.Ceiling(20*dpi.DpiScaleY);y++)
                for(int x=0;x<Math.Ceiling(20*dpi.DpiScaleX);x++)
                    cornerColors.Add(GetPixel(dc,(int)origin.X+x,(int)origin.Y+y));
            }
            finally{ReleaseDC(0,dc);}
            if(!cornerColors.Contains(0x0000FF00)||!cornerColors.Any(color=>((color>>8)&255) is >64 and <240))
                throw new Exception("Recording corners must show the backdrop and blend edge pixels");
            Console.WriteLine("PASS recording corners have partially blended edge pixels");
            Console.WriteLine($"PASS recording preserves foreground; controlled background samples match {red:X6}; no screenshots or microphone");
            typeof(VoiceWindow).GetMethod("ShowReview",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(voice,["Искусственный результат диктовки"]);
            red=await Sample(Brushes.Red);green=await Sample(Brushes.Lime);
            Console.WriteLine($"REVIEW active={voice.IsActive} acrylic={ThemeService.IsAcrylicActive(voice)} nativeAlpha={HwndSource.FromHwnd(handle)!.CompositionTarget.BackgroundColor.A} fill={voice.Background.GetType().Name} red={red:X6} green={green:X6}");
            if(Lethen.Windows.WindowAppearance.CanUseAcrylic&&(!ThemeService.IsAcrylicActive(voice)||!voice.IsActive||red==green))throw new Exception("Review must retain actual visible Acrylic");
            Console.WriteLine($"PASS result Acrylic reacts to controlled background red={red:X6} green={green:X6}");
        }
        finally{voice.Close();stage.Close();}
    }
}
