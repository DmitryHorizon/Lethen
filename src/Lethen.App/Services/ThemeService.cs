using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Lethen.Core;
namespace Lethen.App.Services;

public static class ThemeService
{
    private static bool _dark;
    private static bool _acrylicRequested;
    private static readonly DependencyPropertyKey AcrylicActivePropertyKey=DependencyProperty.RegisterAttachedReadOnly("AcrylicActive",typeof(bool),typeof(ThemeService),new PropertyMetadata(false));
    public static readonly DependencyProperty AcrylicActiveProperty=AcrylicActivePropertyKey.DependencyProperty;
    public static bool GetAcrylicActive(DependencyObject target)=>(bool)target.GetValue(AcrylicActiveProperty);
    public static bool IsAcrylicActive(Window window)=>GetAcrylicActive(window);
    private static readonly DependencyProperty ActivityTrackedProperty=DependencyProperty.RegisterAttached("ActivityTracked",typeof(bool),typeof(ThemeService),new PropertyMetadata(false));
    public static void Apply(AppSettings settings)
    {
        var app=Application.Current;
        _acrylicRequested=settings.WindowMaterial=="Acrylic";
        // System theme selects the fixed surface palette; one user accent drives all colored states.
#pragma warning disable WPF0001
        var mode=settings.Theme switch {"Light"=>ThemeMode.Light,"Dark"=>ThemeMode.Dark,_=>ThemeMode.System};
        if(!Equals(app.ThemeMode,mode))app.ThemeMode=mode;
#pragma warning restore WPF0001
        _dark=settings.Theme=="Dark"||settings.Theme=="System"&&IsDarkSystem();
        if(SystemParameters.HighContrast){
            SetBrush("WindowBackdrop",SystemColors.WindowBrush);SetBrush("Canvas",SystemColors.WindowBrush);
            SetBrush("Surface",SystemColors.WindowBrush);SetBrush("ControlFill",SystemColors.ControlBrush);
            SetBrush("ControlHover",SystemColors.ControlBrush);SetBrush("ControlPressed",SystemColors.ControlBrush);
            SetBrush("PopupSurface",SystemColors.WindowBrush);SetBrush("SelectionFill",SystemColors.ControlBrush);
            SetBrush("DialogSurface",SystemColors.WindowBrush);SetBrush("DialogInputFill",SystemColors.ControlBrush);
            SetBrush("Ink",SystemColors.WindowTextBrush);SetBrush("Muted",SystemColors.WindowTextBrush);
            SetBrush("DisabledInk",SystemColors.GrayTextBrush);SetBrush("PinnedInk",SystemColors.WindowTextBrush);
            SetBrush("Border",SystemColors.WindowTextBrush);SetBrush("InputBorder",SystemColors.WindowTextBrush);
            SetBrush("FocusStroke",SystemColors.HighlightBrush);SetBrush("Accent",SystemColors.HighlightBrush);
            SetBrush("ActiveAccent",SystemColors.HighlightBrush);SetBrush("InactiveAccent",SystemColors.ControlBrush);
            SetBrush("OnAccent",SystemColors.HighlightTextBrush);SetBrush("OnActiveAccent",SystemColors.HighlightTextBrush);
            SetBrush("OnInactiveAccent",SystemColors.ControlTextBrush);
        }else{
            // Neutral Windows surfaces keep outlines and text legible without a blue cast.
            Set("WindowBackdrop",_dark?"#10131A":"#F3F5F8");Set("Canvas",_dark?"#10131A":"#F3F5F8");
            Set("Surface",_dark?"#171B25":"#FFFFFF");Set("ControlFill",_dark?"#19212C":"#FAFAFA");
            Set("ControlHover",_dark?"#1E2530":"#E8EDF4");Set("ControlPressed",_dark?"#141A24":"#DCE3ED");
            Set("PopupSurface",_dark?"#19212C":"#FFFFFF");Set("SelectionFill",_dark?"#273142":"#E3E9F2");
            Set("DialogSurface",_dark?"#171B25":"#FFFFFF");Set("DialogInputFill",_dark?"#232B3A":"#EDF2F8");
            Set("Ink",_dark?"#EFEFEF":"#171B25");Set("PinnedInk",_dark?"#FFFFFF":"#1A1A1A");
            Set("Muted",_dark?"#B2B8C7":"#526071");Set("DisabledInk",_dark?"#969696":"#777777");
            Set("Border",_dark?"#293044":"#CDD5E0");Set("InputBorder",_dark?"#414B60":"#8B98AA");
            Set("FocusStroke",_dark?"#B2B8C7":"#526071");
            var accent=(Color)ColorConverter.ConvertFromString(settings.Accent);
            var canvas=((SolidColorBrush)app.Resources["Canvas"]).Color;
            // A system accent can be very dark. Adjust only its lightness until filled controls stand out.
            var target=_dark?Colors.White:Colors.Black;
            var original=accent;
            for(int step=1;step<=20&&Contrast(accent,canvas)<3;step++)accent=Mix(original,target,step/20d);
            SetBrush("Accent",new SolidColorBrush(accent));SetBrush("ActiveAccent",new SolidColorBrush(accent));
            var onAccent=Contrast(accent,Colors.White)>=Contrast(accent,Colors.Black)?Colors.White:Colors.Black;
                        SetBrush("OnAccent",new SolidColorBrush(onAccent));SetBrush("OnActiveAccent",new SolidColorBrush(onAccent));
            var top=Mix(accent,Colors.White,.22);
            for(int step=1;step<=22&&Math.Max(Math.Min(Contrast(top,Colors.White),Contrast(accent,Colors.White)),Math.Min(Contrast(top,Colors.Black),Contrast(accent,Colors.Black)))<4.5;step++)top=Mix(accent,Colors.White,.22-step*.01);
            var gradient=new LinearGradientBrush(top,accent,new Point(0,0),new Point(0,1));
            var gradientInk=Math.Min(Contrast(top,Colors.White),Contrast(accent,Colors.White)) >= Math.Min(Contrast(top,Colors.Black),Contrast(accent,Colors.Black))?Colors.White:Colors.Black;
            SetBrush("AccentGradient",gradient);
            SetBrush("OnGradient",new SolidColorBrush(gradientInk));
            SetBrush("WaveGradient",new LinearGradientBrush(Mix(accent,Colors.White,.38),accent,new Point(0,0),new Point(0,1)));
            SetBrush("PinnedInk",new SolidColorBrush(accent));
            SetBrush("AccentSoft",new SolidColorBrush(Mix(canvas,accent,.10)));
            var backdrop=new LinearGradientBrush();
            backdrop.StartPoint=new Point(0,0);backdrop.EndPoint=new Point(1,0);
            backdrop.GradientStops.Add(new GradientStop(Mix(canvas,accent,.03),0));
            backdrop.GradientStops.Add(new GradientStop(canvas,.28));
            backdrop.GradientStops.Add(new GradientStop(canvas,1));
            SetBrush("WindowBackdrop",backdrop);
            SetBrush("VoiceBackdrop",new LinearGradientBrush(Mix(canvas,accent,.08),canvas,new Point(0,0),new Point(.65,.75)));
            Set("InactiveAccent",_dark?"#A0A0A0":"#A0A0A0");Set("OnInactiveAccent","#111111");
        }
                if(SystemParameters.HighContrast){SetBrush("AccentGradient",SystemColors.HighlightBrush);SetBrush("OnGradient",SystemColors.HighlightTextBrush);SetBrush("WaveGradient",SystemColors.HighlightBrush);SetBrush("VoiceBackdrop",SystemColors.WindowBrush);SetBrush("AccentSoft",SystemColors.ControlBrush);}
        if(SystemParameters.HighContrast)
        {
            SetBrush("ShotSelectedFill",SystemColors.HighlightBrush);SetBrush("ShotSelectedBorder",SystemColors.HighlightBrush);SetBrush("ShotSelectedInk",SystemColors.HighlightTextBrush);
        }
        else
        {
            Set("ShotSelectedFill",_dark?"#303A4C":"#DBE4F2");Set("ShotSelectedBorder",_dark?"#53617A":"#7185A1");Set("ShotSelectedInk",_dark?"#FFFFFF":"#172235");
        }
        AccentIcons.Apply(((SolidColorBrush)app.Resources["Accent"]).Color,((SolidColorBrush)app.Resources["OnAccent"]).Color);
        if(app is App lethen) lethen.RefreshAccentTrayIcon();
        foreach(Window window in app.Windows)
        {
            // Opening an HWND just to theme an unseen window can fail during Closing.
            if(new System.Windows.Interop.WindowInteropHelper(window).Handle!=0)ApplyWindow(window);
        }
    }
    public static void ApplyWindow(Window window)
    {
        if(window is Lethen.App.Views.OcrSelectionOverlay)return;
        if(!(bool)window.GetValue(ActivityTrackedProperty)){
            window.SetValue(ActivityTrackedProperty,true);
            Lethen.Windows.WindowTaskbarIcon.Track(window);
            window.Activated+=(_,_)=>UpdateActivity(window);
            window.Deactivated+=(_,_)=>UpdateActivity(window);
        }
        UpdateActivity(window);
        if(AccentIcons.WindowIcon is {} icon) window.Icon=icon;
        // Recording remains passive to preserve the caller's focused field. DWM makes
        // inactive Acrylic solid anyway; use the intentional stock surface until review.
        bool requested=_acrylicRequested&&(window is not Lethen.App.Views.VoiceWindow voiceWindow||voiceWindow.IsReview);
        bool acrylic=Lethen.Windows.WindowAppearance.Apply(window,_dark,requested);
        window.SetValue(AcrylicActivePropertyKey,acrylic);
        foreach(var key in new[]{"Surface","DialogSurface","ControlFill","ControlHover","ControlPressed","Muted"})window.Resources.Remove(key);
        var voice=window as Lethen.App.Views.VoiceWindow;
        voice?.ApplyCorners(acrylic);
        if(SystemParameters.HighContrast)
        {
            DitheredBackdrop.Apply(window,null);
            if(voice is null)window.Background=SystemColors.WindowBrush;
            else
            {
                window.Background=Brushes.Transparent;
                voice.BackdropSurface.Background=SystemColors.WindowBrush;
            }
            return;
        }
        if(acrylic)
        {
            DitheredBackdrop.Apply(window,null);
            foreach(var pair in new[]{("Surface",(byte)220),("DialogSurface",(byte)228),("ControlFill",(byte)225),("ControlHover",(byte)238),("ControlPressed",(byte)245)})
            {
                var color=((SolidColorBrush)Application.Current.Resources[pair.Item1]).Color;
                color.A=pair.Item2;var brush=new SolidColorBrush(color);brush.Freeze();window.Resources[pair.Item1]=brush;
            }
            if(!_dark)
            {
                // Keep secondary text readable over the more translucent light background.
                var muted=new SolidColorBrush(Color.FromRgb(70,83,101));muted.Freeze();window.Resources["Muted"]=muted;
            }
            var canvas=((SolidColorBrush)Application.Current.Resources["Canvas"]).Color;
            // Tint the background only. Text, cards and controls retain their own opacity.
            var backdrop=new SolidColorBrush(canvas){Opacity=_dark?.90:.80};
            backdrop.Freeze();window.Background=backdrop;
        }
        else if(window is Lethen.App.Views.QuickWindow){DitheredBackdrop.Apply(window,null);window.SetResourceReference(Window.BackgroundProperty,"Canvas");}
        else
        {
            if(voice is not null)window.Background=Brushes.Transparent;
            DitheredBackdrop.Apply(window,(LinearGradientBrush)Application.Current.Resources[window is Lethen.App.Views.VoiceWindow or Lethen.App.Views.ScreenshotWindow?"VoiceBackdrop":"WindowBackdrop"],voice?.BackdropSurface);
        }
    }
    private static void UpdateActivity(Window window)
    {
        var resources=Application.Current.Resources;
        window.Resources["ActiveAccent"]=resources["Accent"];
        window.Resources["OnActiveAccent"]=resources["OnAccent"];
    }
    private static Color SystemAccent()
    {
        try{var color=SystemParameters.WindowGlassColor;return Color.FromRgb(color.R,color.G,color.B);}
        catch(InvalidOperationException){return SystemColors.HighlightColor;}
    }
    private static double Luminance(Color color)
    {
        static double Linear(byte channel){double value=channel/255d;return value<=.04045?value/12.92:Math.Pow((value+.055)/1.055,2.4);}
        return .2126*Linear(color.R)+.7152*Linear(color.G)+.0722*Linear(color.B);
    }
    private static double Contrast(Color first,Color second){double a=Luminance(first),b=Luminance(second);return (Math.Max(a,b)+.05)/(Math.Min(a,b)+.05);}
    private static Color Mix(Color first,Color second,double weight)=>Color.FromRgb((byte)Math.Round(first.R+(second.R-first.R)*weight),(byte)Math.Round(first.G+(second.G-first.G)*weight),(byte)Math.Round(first.B+(second.B-first.B)*weight));
    private static void Set(string key,string color)=>SetBrush(key,new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)));
    private static void SetBrush(string key,Brush brush){if(brush.CanFreeze)brush.Freeze();Application.Current.Resources[key]=brush;}
    private static bool IsDarkSystem()
    {
        try{
            using var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value&&value==0;
        }
        catch(Exception ex) when(ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException){return false;}
    }
}




