using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Lethen.App;
using Lethen.App.Services;
using Lethen.App.ViewModels;
using Lethen.Core;

internal static partial class Program
{
    private static async Task CheckDesign17(App app)
    {
        Color? baseline=null;
        foreach(var accent in new[]{"#FF0A3D","#60CDFF","#23CE6B","#CCFF00","#C5A0F4","#000000","#FFFFFF"}){
            ThemeService.Apply(app.Settings with{Theme="Dark",Accent=accent});
            var surface=((SolidColorBrush)app.Resources["Surface"]).Color;
            if(baseline is {} previous&&surface!=previous)throw new Exception("Accent changes fixed surfaces");baseline=surface;
            var gradient=(LinearGradientBrush)app.Resources["AccentGradient"];
            if(!gradient.IsFrozen||gradient.StartPoint!=new Point(0,0)||gradient.EndPoint!=new Point(0,1))throw new Exception("Primary gradient must be cached and vertical");
            var backdrop=(LinearGradientBrush)app.Resources["WindowBackdrop"];
            if(backdrop.GradientStops[1].Offset>.3||backdrop.GradientStops.Any(stop=>stop.Color.A!=255))throw new Exception("Backdrop must be opaque with a local tint");
            var ink=((SolidColorBrush)app.Resources["OnGradient"]).Color;
            foreach(var stop in gradient.GradientStops)if(ColorContrast(stop.Color,ink)<4.5)throw new Exception("Unreadable gradient label: "+accent);
        }
        foreach(var lang in new[]{"ru","en"}){
            app.Text.Apply(lang);var model=new SettingsViewModel(app.Settings,app.Text){Accent="#ABC123"};
            if(!model.TryCreate(app.Settings,out var next)||next.Accent!="#ABC123")throw new Exception("Custom accent is not persisted");
            model.Accent="#GGGGGG";if(model.TryCreate(app.Settings,out _))throw new Exception("Malformed accent accepted");
        }
        app.Text.Apply("ru");ThemeService.Apply(app.Settings with{Theme="Dark"});
        app.History.Add(new ClipboardSnapshot(17,null,new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes("Synthetic design fixture\0")}}));
        app.ShowLibrary();await Task.Delay(80);
        var vm=(ShellViewModel)app.Windows.OfType<Lethen.App.Views.LibraryWindow>().Single().DataContext;var card=vm.LibraryItems.Cast<HistoryCard>().Single();
        var screenshotDirectory=Environment.GetEnvironmentVariable("LETHEN_DESIGN_REVIEW_DIRECTORY");
        void Capture(Window window,string name){if(string.IsNullOrWhiteSpace(screenshotDirectory))return;System.IO.Directory.CreateDirectory(screenshotDirectory);window.UpdateLayout();var image=new System.Windows.Media.Imaging.RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);image.Render(window);var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));using var file=System.IO.File.Create(System.IO.Path.Combine(screenshotDirectory,name+".png"));encoder.Save(file);}
        Capture(app.Windows.OfType<Lethen.App.Views.LibraryWindow>().Single(),"library");
        app.ShowSettings();await Task.Delay(80);var settings=app.Windows.OfType<Lethen.App.Views.SettingsWindow>().Single();Capture(settings,"settings");settings.Close();
        vm.ConfirmCopied(card.Id);if(!card.IsCopied)throw new Exception("Missing copy confirmation");
        await Task.Delay(700);vm.ConfirmCopied(card.Id);await Task.Delay(650);if(!card.IsCopied)throw new Exception("Previous timer clears newer confirmation");
        await Task.Delay(650);if(card.IsCopied)throw new Exception("Copy confirmation never resets");
        bool edited=false;var original=card.Entry;vm.TextEdited+=(before,after)=>{edited=ReferenceEquals(before,original)&&after.Text=="Synthetic edited fixture";};
        vm.LibrarySelected=card;vm.OpenDetails.Execute(null);vm.EditText="Synthetic edited fixture";vm.SaveEdit.Execute(null);
        if(!edited||app.History.Entries.Single().Text!="Synthetic edited fixture")throw new Exception("Edited entry not reported to clipboard integration");
        app.History.Clear();
        await CheckVoiceReview(app);
        Console.WriteLine("PASS design17: fixed surfaces, opaque local tint, vertical gradients, text contrast, custom accent, copy confirmation overlap, edit event and voice review");
    }
    private static double ColorContrast(Color a,Color b)
    {
        static double L(Color c){static double F(byte b){double v=b/255d;return v<=.04045?v/12.92:Math.Pow((v+.055)/1.055,2.4);}return .2126*F(c.R)+.7152*F(c.G)+.0722*F(c.B);}
        double x=L(a),y=L(b);return (Math.Max(x,y)+.05)/(Math.Min(x,y)+.05);
    }
}
