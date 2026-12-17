using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lethen.App;
using Lethen.App.Services;
using Lethen.App.ViewModels;
using Lethen.App.Views;
using Lethen.Core;

internal static partial class Program
{
    private static async Task CheckReview171(App app)
    {
        const BindingFlags hidden=BindingFlags.NonPublic|BindingFlags.Instance;
        if(!app.ApplySettings(app.Settings with{HotkeyModifiers=7,HotkeyKey=0x79,Theme="Dark",Accent="#FF0A3D",VoiceEngine="gigaam",Language="ru"},out var error))throw new Exception(error);
        var directory=Environment.GetEnvironmentVariable("LETHEN_DESIGN_REVIEW_DIRECTORY")??System.IO.Path.Combine(app.PortableDirectory,"review171");System.IO.Directory.CreateDirectory(directory);
        void Capture(Window window,string name){window.UpdateLayout();var image=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32);image.Render(window);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));using var file=System.IO.File.Create(System.IO.Path.Combine(directory,name+".png"));encoder.Save(file);}
        app.History.Add(new ClipboardSnapshot(171,null,new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes("Хороший интерфейс помогает сосредоточиться на работе.\nМеньше лишнего — больше полезного.\0")}}));var first=app.History.Entries.Single();app.History.TogglePin(first.Id);
        var visual=new DrawingVisual();using(var drawing=visual.RenderOpen()){drawing.DrawRectangle(new SolidColorBrush(Color.FromRgb(27,33,46)),null,new Rect(0,0,280,110));drawing.DrawEllipse(new SolidColorBrush(Color.FromRgb(255,10,61)),null,new Point(90,50),35,35);drawing.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(60,71,95)),null,new Rect(135,45,80,65),12,12);drawing.DrawLine(new Pen(Brushes.White,1),new Point(50,80),new Point(220,15));}var bitmap=new RenderTargetBitmap(280,110,96,96,PixelFormats.Pbgra32);bitmap.Render(visual);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));using var stream=new System.IO.MemoryStream();png.Save(stream);
        app.History.Add(new ClipboardSnapshot(172,null,new Dictionary<string,byte[]>{{"PNG",stream.ToArray()}},"280 × 110"));var picture=app.History.Entries.First(e=>e.Kind=="Image");
        app.History.Add(new ClipboardSnapshot(173,null,new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes("https://github.com/DmitryHorizon/Lethen\0")}}));var link=app.History.Entries.First(e=>e.Kind=="Url");
        var work=app.History.CreateCollection("Работа");var personal=app.History.CreateCollection("Личное");app.History.SetCollectionMembership(first.Id,work.Id,true);app.History.SetCollectionMembership(picture.Id,work.Id,true);app.History.Move(first.Id,link.Id,false);app.History.Move(picture.Id,link.Id,false);
        app.ShowLibrary();await Task.Delay(100);var library=app.Windows.OfType<LibraryWindow>().Single();library.Width=1080;library.Height=850;var vm=(ShellViewModel)library.DataContext;vm.Status="";vm.Shortcut="Ctrl + Alt + V";await Task.Delay(100);library.UpdateLayout();
        var list=(ListBox)library.FindName("HistoryList");var card=vm.LibraryItems.Cast<HistoryCard>().First(c=>c.Id==first.Id);list.ScrollIntoView(card);list.UpdateLayout();var row=(ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(card);
        var grip=Visuals<FrameworkElement>(row).Single(e=>Equals(e.Tag,"ReorderGrip"));var check=Visuals<CheckBox>(row).Single();var kind=Visuals<TextBlock>(row).First(t=>t.Text=="Текст");
        if(Math.Abs(grip.TranslatePoint(new Point(),row).Y-kind.TranslatePoint(new Point(),row).Y)>20||Math.Abs(check.TranslatePoint(new Point(),row).Y-kind.TranslatePoint(new Point(),row).Y)>20)throw new Exception("Grip/checkbox not in card heading");
        var sourceBorders=Visuals<Border>(row).Where(b=>b.Name=="RecordSurface").ToArray();if(sourceBorders.Length!=1)throw new Exception("Missing shared card surface");
        var surface=sourceBorders.Single();if(!new Rect(surface.TranslatePoint(new Point(),row),surface.RenderSize).Contains(grip.TranslatePoint(new Point(8,8),row)))throw new Exception("Grip still outside the card");
        Capture(library,"library");card.IsMarked=true;await Task.Delay(30);Capture(library,"library-selected");card.IsMarked=false;
        var layer=AdornerLayer.GetAdornerLayer(list)!;var ghostType=typeof(App).Assembly.GetType("Lethen.App.Services.ReorderPreview")!;var ghost=(Adorner)Activator.CreateInstance(ghostType,list,row)!;layer.Add(ghost);ghostType.GetMethod("MoveTo")!.Invoke(ghost,[new Point(370,170)]);var indicatorType=typeof(App).Assembly.GetType("Lethen.App.Services.ReorderIndicator")!;var indicator=(Adorner)Activator.CreateInstance(indicatorType,list)!;layer.Add(indicator);var target=(ListBoxItem)list.ItemContainerGenerator.ContainerFromIndex(1);indicatorType.GetMethod("ShowAt")!.Invoke(indicator,[target,false]);await Task.Delay(30);vm.Status="";Capture(library,"library-drag");layer.Remove(indicator);layer.Remove(ghost);
        var quick=new QuickWindow(false){DataContext=vm,Width=380,Height=610,AllowClose=true};quick.Show();ThemeService.ApplyWindow(quick);await Task.Delay(80);if(quick.Background is not SolidColorBrush)throw new Exception("Quick still has a background gradient");Capture(quick,"quick");quick.Close();
        app.ShowSettings();await Task.Delay(70);var settings=app.Windows.OfType<SettingsWindow>().Single();var swatches=Visuals<Button>(settings).Where(b=>b.Style==app.Resources["AccentSwatch"]).ToArray();if(swatches.Length!=5)throw new Exception("Accent swatches missing");var colors=swatches.Select(b=>((SolidColorBrush)b.Background).Color).ToArray();swatches[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Task.Delay(60);swatches=Visuals<Button>(settings).Where(b=>System.Windows.Automation.AutomationProperties.GetItemType(b)=="AccentSwatch").ToArray();if(!Equals(swatches[1].Tag,"Selected")||swatches.Select(b=>((SolidColorBrush)b.Background).Color).Where((c,i)=>c!=colors[i]).Any())throw new Exception("Swatch selection: tag="+swatches[1].Tag+"; accent="+((SettingsViewModel)settings.DataContext).Accent+"; fills="+string.Join(",",swatches.Select(b=>((SolidColorBrush)b.Background).Color.ToString())));swatches[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Task.Delay(30);if(Visuals<Button>(settings).Any(b=>Equals(b.Content,"Предпросмотр")))throw new Exception("Unused preview button remains");Capture(settings,"settings");var accentInput=(TextBox)settings.FindName("AccentInput");accentInput.Text="#";await Task.Delay(40);accentInput.Text="#FF0A3D";await Task.Delay(40);if(((SettingsViewModel)settings.DataContext).Accent!="#FF0A3D")throw new Exception("HEX input did not apply immediately");settings.Close();
        var voice=new VoiceWindow(app.Settings,app.VoiceModule,app.Text,_=>Task.FromResult(true),_=>true,_=>Task.FromResult(true));voice.Show();ThemeService.ApplyWindow(voice);typeof(VoiceWindow).GetMethod("ShowRecordingState",hidden)!.Invoke(voice,null);var meter=typeof(VoiceWindow).GetMethod("UpdateRecordingDisplay",hidden)!;for(int i=0;i<33;i++)meter.Invoke(voice,[37d,(float)(.12+.6*Math.Exp(-Math.Pow((i-16)/8d,2))*(.5+.5*Math.Abs(Math.Sin(i*1.8))))]);await Task.Delay(50);voice.UpdateLayout();Capture(voice,"voice-recording");
        var timer=(TextBlock)typeof(VoiceWindow).GetField("_elapsed",hidden)!.GetValue(voice)!;var actions=(WrapPanel)typeof(VoiceWindow).GetField("_actions",hidden)!.GetValue(voice)!;if(Math.Abs(timer.TransformToAncestor(voice).Transform(new Point()).Y-actions.TransformToAncestor(voice).Transform(new Point()).Y)>20)throw new Exception("Recording clock/actions not on same baseline");
        if(voice.BackdropSurface.CornerRadius!=new CornerRadius(20))throw new Exception("Voice corners do not match mockup");
        typeof(VoiceWindow).GetMethod("ShowReview",hidden)!.Invoke(voice,["Попробуйте провести такое дизайнерское упражнение: нарисуйте поле сверху вниз, а потом попробуйте придумать, какие интересные игровые механики скрываются за каждой клеткой.\n\nВы быстро поймёте, что там на самом деле почти ничего не происходит."]);await Task.Delay(60);Capture(voice,"voice-result");voice.Close();
        foreach(var entry in app.History.Entries){if(entry.IsPinned)app.History.TogglePin(entry.Id);foreach(var id in entry.CollectionIds)app.History.SetCollectionMembership(entry.Id,id,false);}app.History.Clear();
        Console.WriteLine("PASS review171: internal grip/checkbox, card heading, in-memory reorder preview, flat Quick, stable accent swatches, immediate color selection, recording layout/corners; screenshots="+directory);
    }
}








