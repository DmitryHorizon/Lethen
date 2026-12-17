using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lethen.App;
using Lethen.App.Views;
using Lethen.App.ViewModels;

internal static partial class Program
{
    private static async Task CheckSettingsRevision(App app)
    {
        if(!app.ApplySettings(app.Settings with{HotkeyModifiers=7,HotkeyKey=0x79},out var shortcutError))throw new Exception(shortcutError);
        foreach(var language in new[]{"ru","en"})
        foreach(var theme in new[]{"Dark","Light"})
        {
            if(!app.ApplySettings(app.Settings with{Language=language,Theme=theme},out var settingsError))throw new Exception(settingsError);
            var window=new SettingsWindow(app);window.Show();await Task.Delay(80);window.UpdateLayout();
            if(window.ResizeMode!=ResizeMode.CanResize||System.Windows.Shell.WindowChrome.GetWindowChrome(window).CaptionHeight!=36)
                throw new Exception("Settings must have a resizable frame and draggable caption");
            var groups=(StackPanel)window.FindName("SettingsSections");
            var search=(TextBox)window.FindName("SettingsSearchBox");
            var sections=groups.Children.OfType<StackPanel>().ToArray();
            if(sections.Any(section=>section.Visibility==Visibility.Visible&&!Equals(section.Tag,"general")))throw new Exception("Initial settings page mixes sections");
            search.Text="GigaAM";await Task.Delay(40);
            if(sections.Count(section=>section.Visibility==Visibility.Visible)!=1||!Equals(sections.Single(section=>section.Visibility==Visibility.Visible).Tag,"modules"))
                throw new Exception("Search must find model choices across pages");
            search.Text="missing-fixture-123456";await Task.Delay(40);
            if(((TextBlock)window.FindName("SettingsNoResults")).Visibility!=Visibility.Visible)throw new Exception("Empty search state missing");
            search.Clear();
            var model=(SettingsViewModel)window.DataContext;model.VoiceEngine="gigaam";
            if(!model.TryCreate(app.Settings,out var next)||next.VoiceEngine!="gigaam")throw new Exception("Voice model choice not persisted");
            foreach(var section in new[]{"history","modules","about","general"})
            {
                var button=Visuals<Button>(window).Single(button=>Equals(button.Tag,section));
                button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));await Task.Delay(30);
                if(sections.Any(group=>group.Visibility==Visibility.Visible&&!Equals(group.Tag,section)))throw new Exception("Section switching leaks other settings");
                if(language=="ru"&&theme=="Dark")
                {
                    window.UpdateLayout();
                    var page=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);page.Render(window);
                    var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(page));
                    using var output=System.IO.File.Create(System.IO.Path.Combine(app.PortableDirectory,$"settings-page-{section}.png"));png.Save(output);
                }
            }
            // Capture only synthetic SettingsWindow, never the desktop/history.
            var bitmap=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(window);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using(var file=System.IO.File.Create(System.IO.Path.Combine(app.PortableDirectory,$"settings-{language}-{theme}.png")))encoder.Save(file);
            Console.WriteLine($"PASS settings sections, search, model preference and {language}/{theme}; fixture={app.PortableDirectory}");
            model.VoiceEnabled=false;window.Close();
        }
        await CheckVoiceReview(app);
    }
}
