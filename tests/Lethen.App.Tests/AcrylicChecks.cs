using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Lethen.App;
using Lethen.App.Services;
using Lethen.App.ViewModels;
using Lethen.App.Views;
using Lethen.Core;
using Lethen.Windows;

internal static partial class Program
{
    private static async Task CheckAcrylic(App app)
    {
        if(new AppSettings().WindowMaterial!="Solid"||(new AppSettings{WindowMaterial="invalid"}).Normalize().WindowMaterial!="Solid")throw new Exception("Unsafe material default");
        if(!app.ApplySettings(app.Settings with{HotkeyModifiers=7,HotkeyKey=0x79,Theme="Dark",WindowMaterial="Solid"},out var error))throw new Exception(error);
        app.ShowLibrary();var library=app.Windows.OfType<LibraryWindow>().Single();await Task.Delay(120);
        var solid=library.Background;
        foreach(var theme in new[]{"Dark","Light"})
        {
            app.ApplySettings(app.Settings with{Theme=theme,WindowMaterial="Acrylic"},out _);await Task.Delay(100);
            if(WindowAppearance.CanUseAcrylic)
            {
                if(!ThemeService.IsAcrylicActive(library)||library.Background is not SolidColorBrush brush||Math.Abs(brush.Opacity-(theme=="Dark"?.9:.8))>.001)throw new Exception("Acrylic was not exposed through the client surface");
                if(HwndSource.FromHwnd(new WindowInteropHelper(library).Handle)!.CompositionTarget.BackgroundColor.A!=0)throw new Exception("Opaque native target covers Acrylic");
                var before=library.Background;
                var shell=(ShellViewModel)library.DataContext;shell.Symbols.OpenEmoji.Execute(null);library.UpdateLayout();await Task.Delay(160);
                if(!ReferenceEquals(before,library.Background))throw new Exception("Images rebuild Acrylic background");shell.Symbols.Close.Execute(null);
            }
            var quick=new QuickWindow(false){DataContext=library.DataContext,AllowClose=true};quick.Show();ThemeService.ApplyWindow(quick);await Task.Delay(100);
            if(WindowAppearance.CanUseAcrylic && (!ThemeService.IsAcrylicActive(quick)||quick.Background is not SolidColorBrush quickFill||Math.Abs(quickFill.Opacity-(theme=="Dark"?.9:.8))>.001))throw new Exception("Quick Acrylic must keep a uniform translucent tint");quick.Close();
            app.ShowSettings();var settings=app.Windows.OfType<SettingsWindow>().Single();await Task.Delay(100);
            var picker=(ComboBox)settings.FindName("ThemePicker");if(picker.Items.Count!=6||!Equals(picker.SelectedValue,theme+":Acrylic")||settings.FindName("MaterialPicker") is not null)throw new Exception("Combined theme picker missing");
            picker.SelectedValue=theme+":Solid";await Task.Delay(100);
            if(ThemeService.IsAcrylicActive(library)||System.Windows.Shell.WindowChrome.GetWindowChrome(library).GlassFrameThickness!=new Thickness(0))throw new Exception("Opaque mode did not restore without restart");
            picker.SelectedValue=theme+":Acrylic";await Task.Delay(100);settings.Close();
            var restored=new Lethen.Storage.PortableSettingsStore(app.PortableDirectory).Load();if(restored.Settings.WindowMaterial!="Acrylic")throw new Exception("Material choice is not persisted");
        }
        app.ApplySettings(app.Settings with{Theme="Dark",WindowMaterial="Acrylic"},out _);
        var voice=new VoiceWindow(app.Settings,app.VoiceModule,app.Text,_=>Task.FromResult(true),_=>true);voice.Show();ThemeService.ApplyWindow(voice);await Task.Delay(150);
        if(WindowAppearance.CanUseAcrylic)
        {
            if(voice.IsActive)throw new Exception("Acrylic recording steals caller focus");
            if(ThemeService.IsAcrylicActive(voice)||voice.ResizeMode!=ResizeMode.NoResize||voice.BackdropSurface.CornerRadius!=new CornerRadius(20))throw new Exception("Passive recording must use an intentional opaque frame");
            VoiceHitTest(new WindowInteropHelper(voice).Handle,0x112,0xF030,0);await Task.Delay(30);
            if(voice.WindowState!=WindowState.Normal)throw new Exception("Recording can maximize");
        }
        typeof(VoiceWindow).GetMethod("ShowReview",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(voice,["Искусственный результат диктовки."]);await Task.Delay(100);
        if(!double.IsPositiveInfinity(voice.MaxWidth)||voice.ResizeMode!=ResizeMode.CanResize||WindowAppearance.CanUseAcrylic&&!ThemeService.IsAcrylicActive(voice))throw new Exception("Acrylic result lost resizing or material");
        voice.Close();
        app.ApplySettings(app.Settings with{Theme="Dark",WindowMaterial="Solid"},out _);
        if(ThemeService.IsAcrylicActive(library))throw new Exception("Acrylic remains enabled in solid mode");
        app.Text.Apply("en");var english=new SettingsViewModel(app.Settings,app.Text);if(english.WindowMaterials[0].Label!="Opaque"||english.WindowMaterials[1].Label!="Acrylic")throw new Exception("English material labels missing");app.Text.Apply("ru");
        Console.WriteLine("PASS material defaults/normalization, live opaque/Acrylic switch, native alpha/glass, dense cards, emoji cached background, Dark/Light and portable persistence; available="+WindowAppearance.CanUseAcrylic);
    }

    private static void StartAcrylicDemo(App app)
    {
        if(!app.ApplySettings(app.Settings with{HotkeyModifiers=7,HotkeyKey=0x79,Theme="Dark",Accent="#60CDFF",WindowMaterial="Acrylic",VoiceEngine="gigaam"},out var problem))throw new Exception(problem);
        var library=app.Windows.OfType<LibraryWindow>().Single();library.Hide();
        void Note(uint sequence,string text)=>app.History.Add(new ClipboardSnapshot(sequence,null,new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes(text+"\0")}}));
        Note(201,"Идеи под рукой.\nЗакрепляйте важное и возвращайтесь к работе.");var first=app.History.Entries.Single();app.History.TogglePin(first.Id);
        Note(202,"https://github.com/DmitryHorizon/Lethen");
        Note(203,"Следующий шаг — собрать всё в одном месте.\nЗаметки, изображения и голосовой ввод остаются рядом.");
        var collection=app.History.CreateCollection("Проект");app.History.SetCollectionMembership(first.Id,collection.Id,true);
        for(int i=0;i<14;i++)Note((uint)(300+i),"Тестовая запись "+(i+1)+"\nМожно перетащить за точки в заголовке.\nПоднесите к краю списка и удерживайте.");
        var shell=(ShellViewModel)library.DataContext;shell.Status="";shell.HistoryMode="История: 30 дней · Запись включена";
        var area=SystemParameters.WorkArea;
        var stage=new Window{Title="Lethen · Acrylic Studio",Width=Math.Min(1240,area.Width-40),Height=Math.Min(880,area.Height-40),Left=area.Left+20,Top=area.Top+20,WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=true};
        var canvas=new Canvas{ClipToBounds=true,Background=new SolidColorBrush(Color.FromRgb(18,37,65))};
        var scenery=new DrawingVisual();using(var dc=scenery.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(21,73,109),Color.FromRgb(33,31,71),new Point(0,0),new Point(1,1)),null,new Rect(0,0,1240,880));
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(42,164,195)),null,new Point(190,310),330,300);
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(148,83,180)),null,new Point(1070,320),380,260);
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(231,142,111)),null,new Point(980,880),330,310);
            for(int i=0;i<15;i++)dc.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(70,230,245,255)),2),new Point(0,180+i*42),new Point(1240,60+i*42));
        }
        var wallpaper=new System.Windows.Controls.Image();
        // DrawingImage is a Media type; use the shared immutable vector scene directly.
        var group=new DrawingGroup();using(var dc=group.Open())dc.DrawRectangle(new VisualBrush(scenery),null,new Rect(0,0,1240,880));
        wallpaper.Source=new DrawingImage(group);wallpaper.Width=stage.Width;wallpaper.Height=stage.Height;wallpaper.Stretch=Stretch.Fill;canvas.Children.Add(wallpaper);
        var toolbar=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(14,12,0,0)};canvas.Children.Add(toolbar);
        stage.Content=canvas;stage.Show();
        var quick=new QuickWindow(false){DataContext=shell,AllowClose=true,Width=390,Height=640,Owner=stage,Title="Lethen · Acrylic Preview · Quick"};
        SettingsWindow? settings=null;VoiceWindow? voice=null;
        void HideScenes(){library.Hide();quick.Hide();if(settings is not null){settings.Close();settings=null;}if(voice is not null){voice.Close();voice=null;}}
        void Place(Window window,double width,double height)
        {
            window.WindowStartupLocation=WindowStartupLocation.Manual;window.Width=width;window.Height=height;window.Left=stage.Left+(stage.Width-width)/2;window.Top=stage.Top+78;
            if(window.Owner is null)window.Owner=stage;
            window.Show();ThemeService.ApplyWindow(window);if(window is not VoiceWindow)window.Activate();
            Console.WriteLine("SCENE "+window.Title+" acrylic="+ThemeService.IsAcrylicActive(window));
        }
        void Scene(string scene)
        {
            HideScenes();
            switch(scene)
            {
                case "Library":library.Title="Lethen · Acrylic Preview · Library";Place(library,Math.Min(1080,stage.Width-56),Math.Min(720,stage.Height-110));break;
                case "Quick":Place(quick,390,Math.Min(640,stage.Height-110));break;
                case "Settings":settings=new SettingsWindow(app){Owner=stage,Title="Lethen · Acrylic Preview · Settings"};Place(settings,920,Math.Min(720,stage.Height-110));break;
                case "Voice":voice=new VoiceWindow(app.Settings,app.VoiceModule,app.Text,_=>Task.FromResult(true),_=>true){Owner=stage,Title="Lethen · Acrylic Preview · Voice"};Place(voice,460,276);var flags=BindingFlags.Instance|BindingFlags.NonPublic;typeof(VoiceWindow).GetMethod("ShowRecordingState",flags)!.Invoke(voice,null);for(int i=0;i<33;i++)typeof(VoiceWindow).GetMethod("UpdateRecordingDisplay",flags)!.Invoke(voice,[37d,(float)(.08+.65*Math.Exp(-Math.Pow((i-16)/8d,2))*(.55+.45*Math.Abs(Math.Sin(i*1.6))))]);break;
            }
        }
        foreach(var pair in new[]{("Библиотека","Library"),("Quick View","Quick"),("Настройки","Settings"),("Голосовой ввод","Voice")})
        {var button=new Button{Content=pair.Item1,Margin=new Thickness(0,0,8,0)};button.Click+=(_,_)=>Scene(pair.Item2);toolbar.Children.Add(button);}
        var material=new Button{Content="Непрозрачный / Акрил",Margin=new Thickness(12,0,8,0)};material.Click+=(_,_)=>app.ApplySettings(app.Settings with{WindowMaterial=app.Settings.WindowMaterial=="Solid"?"Acrylic":"Solid"},out _);toolbar.Children.Add(material);
        var review=new Button{Content="Результат",Margin=new Thickness(0,0,8,0)};review.Click+=(_,_)=>{Scene("Voice");typeof(VoiceWindow).GetMethod("ShowReview",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(voice,["Тестовый результат диктовки. Здесь можно проверить акрил и редактирование текста."]);};toolbar.Children.Add(review);
        var light=new Button{Content="Светлая / Тёмная",Margin=new Thickness(0,0,8,0)};light.Click+=(_,_)=>app.ApplySettings(app.Settings with{Theme=app.Settings.Theme=="Light"?"Dark":"Light"},out _);toolbar.Children.Add(light);
        var close=new Button{Content="Закончить"};close.Click+=(_,_)=>{app.History.Clear(true);app.Shutdown();};toolbar.Children.Add(close);
        stage.Closed+=(_,_)=>{app.History.Clear(true);app.Shutdown();};
        stage.Show();Scene("Library");
        var timeout=new DispatcherTimer{Interval=TimeSpan.FromMinutes(20)};timeout.Tick+=(_,_)=>{timeout.Stop();app.History.Clear(true);app.Shutdown();};timeout.Start();
        Console.WriteLine("READY Acrylic Studio; synthetic data only; no microphone or Clipboard watcher; available="+WindowAppearance.CanUseAcrylic);
    }
}
