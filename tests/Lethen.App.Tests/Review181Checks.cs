using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using Lethen.App;
using Lethen.App.Services;
using Lethen.App.ViewModels;
using Lethen.App.Views;
using Lethen.Core;
using Lethen.Storage;
using Lethen.Windows;

internal static partial class Program
{
    private static async Task CheckReview181(App app)
    {
        void Check(bool condition,string label){if(!condition)throw new Exception(label);Console.WriteLine("PASS "+label);}
        async Task CheckWindowRestore(Window window,string title)
        {
            await Task.Delay(40);
            var before=WindowPlacement.ReadNormalPlacement(window)??throw new Exception("Missing normal bounds");
            SystemCommands.MaximizeWindow(window);
            await Task.Delay(110);
            Check(window.WindowState==WindowState.Maximized,title+" maximizes");
            SystemCommands.RestoreWindow(window);
            await Task.Delay(110);
            var after=WindowPlacement.ReadNormalPlacement(window);
            Check(after is not null&&before.Display==after.Display&&Math.Abs(before.Width-after.Width)<=2&&
                Math.Abs(before.Height-after.Height)<=2&&Math.Abs(before.Left-after.Left)<=2&&Math.Abs(before.Top-after.Top)<=2,
                title+" restores its original monitor, size and position");
        }
        app.ShowLibrary();var library=app.Windows.OfType<LibraryWindow>().Single();
        await CheckWindowRestore(library,"Library");
        var shell=(ShellViewModel)library.DataContext;
        var z=app.History.CreateCollection("Z last alphabetically");
        var a=app.History.CreateCollection("A first alphabetically");
        var m=app.History.CreateCollection("M middle alphabetically");
        await Task.Delay(100);library.UpdateLayout();
        Check(shell.LibraryScopes.Where(x=>x.IsCollection).Select(x=>x.Name).SequenceEqual(new[]{z.Name,a.Name,m.Name}),"Sidebar respects stored collection order");
        shell.SelectedLibraryScope=shell.LibraryScopes.Single(x=>x.Id==a.Id.ToString());
        Check(shell.MoveCollection(m.Id,z.Id,false),"Collection can move before another collection");
        await Task.Delay(60);
        Check(shell.LibraryScopes.Where(x=>x.IsCollection).Select(x=>x.Id).SequenceEqual(new[]{m.Id,z.Id,a.Id}.Select(x=>x.ToString()))&&shell.SelectedLibraryScope?.Id==a.Id.ToString(),"Collection selection survives reorder");
        Check(!shell.MoveCollection(m.Id,m.Id,false)&&!shell.MoveCollection(Guid.NewGuid(),a.Id,true),"Invalid and same-collection moves are ignored");
        Check(shell.MoveCollection(m.Id,a.Id,true),"Collection can move to the end");
        var list=(ListBox)library.FindName("CollectionList");library.UpdateLayout();
        var scope=shell.LibraryScopes.Single(x=>x.Id==z.Id.ToString());list.ScrollIntoView(scope);library.UpdateLayout();
        var row=(ListBoxItem)list.ItemContainerGenerator.ContainerFromItem(scope);
        Check(Visuals<Border>(row).Any(x=>Equals(x.Tag,"CollectionGrip")&&x.IsVisible),"Collection drag grip is visible");
        var layer=AdornerLayer.GetAdornerLayer(list)!;
        var type=typeof(App).Assembly.GetType("Lethen.App.Services.ReorderIndicator")!;
        var indicator=(Adorner)Activator.CreateInstance(type,list)!;
        var before=Capture(layer);layer.Add(indicator);type.GetMethod("ShowAt")!.Invoke(indicator,[row,false]);layer.UpdateLayout();
        var after=Capture(layer);layer.Remove(indicator);
        Check(before.Zip(after).Count(x=>x.First!=x.Second)>60,"Collection insertion line is rendered");
        var flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var moving=typeof(LibraryWindow).GetField("_movingCollection",flags)!;
        var drop=typeof(LibraryWindow).GetMethod("CollectionList_Drop",flags)!;
        var constructor=typeof(DragEventArgs).GetConstructors(flags).Single(x=>x.GetParameters().Length==5);
        DragEventArgs DropArgs()=> (DragEventArgs)constructor.Invoke([new DataObject("Lethen.Library.CollectionReorder",m.Id.ToString()),DragDropKeyStates.LeftMouseButton,DragDropEffects.Move,row,new Point(0,0)]);
        var ignored=DropArgs();ignored.RoutedEvent=DragDrop.DropEvent;ignored.Source=row;drop.Invoke(library,[list,ignored]);
        Check(app.History.Collections[0].Id==z.Id,"External drop cannot reorder collections");
        moving.SetValue(library,(Guid?)m.Id);
        try{var args=DropArgs();args.RoutedEvent=DragDrop.DropEvent;args.Source=row;drop.Invoke(library,[list,args]);Check(args.Effects==DragDropEffects.Move&&app.History.Collections[0].Id==m.Id,"Collection drop handler commits the indicated move");}
        finally{moving.SetValue(library,null);}
        var icon=(System.Windows.Shapes.Path)library.FindName("CaptureStateIcon");
        shell.IsPaused=false;await Task.Delay(20);var pausedIcon=icon.Data;
        shell.IsPaused=true;await Task.Delay(20);
        Check(!Equals(pausedIcon,icon.Data)&&Equals(icon.Data,app.Resources["IconPlay"]),"Pause and resume have different icons");shell.IsPaused=false;
        shell.SelectedLibraryScope=shell.LibraryScopes.Single(scope=>scope.Id=="all");
        app.History.Add(new ClipboardSnapshot(0,null,new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes("synthetic pin check\0")}}));
        var pinFixture=app.History.Entries.Single();
        app.History.TogglePin(pinFixture.Id);
        await Task.Delay(30);
        CheckPinVisual(app);
        var pin=Visuals<Path>(library).First(path=>path.Name=="PinGlyph");
        Check(Equals(pin.Data,app.Resources["IconPinFilled"])&&!pin.Data.Bounds.IsEmpty,"A pinned record displays the filled Lucide pin in the current accent color");
        app.History.TogglePin(pinFixture.Id);
        await Task.Delay(30);
        library.UpdateLayout();
        var unpinned=Visuals<Path>(library).FirstOrDefault(path=>path.Name=="PinGlyph");
        Check(!app.History.Entries.Single().IsPinned&&Equals(unpinned?.Data,app.Resources["IconPin"]),"Unpinning restores the outline Lucide pin");
        var logo=Visuals<System.Windows.Shapes.Path>(library).Single(x=>x.Data==app.Resources["BrandText"]);
        Check(logo.HorizontalAlignment==HorizontalAlignment.Center&&logo.Margin.Left==logo.Margin.Right,"Sidebar wordmark is centered");

        foreach(var language in new[]{"ru","en"})
        {
            app.Text.Apply(language);
            var model=new SettingsViewModel(app.Settings with{Theme="System",WindowMaterial="Acrylic"},app.Text);
            Check(model.ThemeChoice=="System:Acrylic"&&model.Themes.Length==6,"Old system/Acrylic settings remain representable: "+language);
            foreach(var choice in model.Themes)
            {
                model.ThemeChoice=choice.Value;
                Check(model.TryCreate(app.Settings,out var next)&&next.Theme+":"+next.WindowMaterial==choice.Value,"Combined theme roundtrip: "+choice.Label);
            }
        }
        app.Text.Apply("ru");app.ShowSettings();var settings=app.Windows.OfType<SettingsWindow>().Single();await Task.Delay(60);
        Check(settings.FindName("AboutLogo") is System.Windows.Shapes.Path p&&p.Data==app.Resources["BrandWordmark"],"About uses full vector logo");
        var aboutLogo=(Path)settings.FindName("AboutLogo");
        Check(aboutLogo.ToolTip is ToolTip{Content:TextBlock wish}&&wish.Inlines.OfType<Run>().Last() is {Text:" ♥"} heart&&
            heart.Foreground==app.Resources["Accent"]&&settings.FindName("AboutWish") is null,"Hovering on the About logo reveals a filled accent-colored heart without expanding the page");
        await CheckWindowRestore(settings,"Settings");
        var settingsPanel=(Panel)settings.FindName("SettingsSections");
        var repository=LogicalTreeHelper.GetChildren(settingsPanel).OfType<StackPanel>()
            .Single(panel=>Equals(panel.Tag,"about")).Children.OfType<Button>().Single(button=>Equals(button.Content,"GitHub • Dmitry Horizon"));
        Check(Equals(repository.Tag,app.Resources["GitHubMark"])&&repository.ContentTemplate is not null,"The repository button uses GitHub's official mark");
        var footerClose=Visuals<Button>(settings).Single(button=>Equals(button.Content,app.Text["CloseDetails"]));
        Check(footerClose.ContentTemplate is null,"Settings footer close stays text-only");
        settings.Close();
        var editor=new ScreenshotWindow(new ScreenshotDocument(ScreenshotFixture(100,100)),app.Text,
            _=>Task.FromResult(false),_=>false,_=>Task.FromResult(false),_=>Task.CompletedTask,_=>Task.FromResult(false),()=>"Test");
        Check(editor.Width==1000&&editor.Height==720&&ReferenceEquals(FocusManager.GetFocusedElement(editor),editor.Viewport),
            "The screenshot editor opens at 1000 by 720 with initial focus assigned to the canvas");
        foreach(string key in new[]{"CaptionButton","CloseCaptionButton","QuickCloseButton"})
        {
            var button=new Button{Style=(Style)app.Resources[key]};
            var triggers=((ControlTemplate)button.Style.Setters.OfType<Setter>().Single(setter=>setter.Property==Control.TemplateProperty).Value)
                .Triggers.OfType<Trigger>().ToArray();
            var hover=triggers.Single(trigger=>trigger.Property==UIElement.IsMouseOverProperty);
            Check(triggers.All(trigger=>trigger.Property!=UIElement.IsKeyboardFocusedProperty)&&
                ReferenceEquals(button.FocusVisualStyle,app.Resources["CaptionKeyboardFocus"])&&
                hover.Setters.OfType<Setter>().Any(setter=>setter.TargetName=="CaptionSurface"&&setter.Property==Border.BackgroundProperty),
                key+" uses keyboard-only WPF focus visuals and separate hover fill");
        }
        var initial=WindowPlacement.ReadNormalPlacement(library)! with{Width=900,Height=650,Maximized=true};
        WindowPlacement.Restore(editor,initial);
        app.RememberWindow(editor,initial,(prefs,placement)=>prefs with{ScreenshotPlacement=placement});
        editor.Show();
        await Task.Delay(90);
        Check(editor.WindowState==WindowState.Maximized,"Editor reopens in its saved maximized state");
        SystemCommands.RestoreWindow(editor);
        await Task.Delay(110);
        Check(WindowPlacement.ReadNormalPlacement(editor) is {Width:>=898 and <=902,Height:>=648 and <=652},"A previously maximized editor restores its saved windowed dimensions");
        await CheckWindowRestore(editor,"Screenshot editor");
        var handle=new System.Windows.Interop.WindowInteropHelper(editor).Handle;
        var bounds=new BoundsMonitor{Size=System.Runtime.InteropServices.Marshal.SizeOf<BoundsMonitor>()};
        Check(BoundsGetMonitorInfo(BoundsMonitorFromWindow(handle,2),ref bounds),"Editor monitor work area is available");
        bool reproduced=false;
        void SimulateFailedNativeRestore(object? sender,EventArgs args)
        {
            if(editor.WindowState!=WindowState.Normal)return;
            reproduced=MoveTestWindow(handle,0,bounds.Work.Left,bounds.Work.Top,bounds.Work.Right-bounds.Work.Left,
                bounds.Work.Bottom-bounds.Work.Top,0x0014);
        }
        editor.StateChanged+=SimulateFailedNativeRestore;
        SystemCommands.MaximizeWindow(editor);
        await Task.Delay(110);
        SystemCommands.RestoreWindow(editor);
        await Task.Delay(110);
        editor.StateChanged-=SimulateFailedNativeRestore;
        Check(reproduced&&WindowPlacement.ReadNormalPlacement(editor) is {Width:>=898 and <=902,Height:>=648 and <=652},
            "If native restore leaves work-area dimensions, the editor recovers its last windowed size");
        editor.Close();
        var saved=new SavedWindowPlacement("test",32,24,800,600,false);
        var secondary=new Rect(-2560,-300,2560,1360);
        Check(WindowPlacement.CalculateRestoredBounds(secondary,saved,1.5,true)==new Rect(-2512,-264,1200,900),"Secondary-monitor bounds account for negative coordinates and mixed DPI");
        var fallback=new Rect(0,0,1024,720);
        Check(WindowPlacement.CalculateRestoredBounds(fallback,saved,1.5,false)==fallback,"Missing monitor fits the saved window entirely within the available display");

        // A separate empty portable root exercises actual persistence; never opens user history.
        string root=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"Lethen-reorder181-"+Guid.NewGuid().ToString("N"));System.IO.Directory.CreateDirectory(root);
        Guid[] expected;
        using(var history=new MemoryHistoryStore())
        using(var persistence=new HistoryPersistence(history,root,ClipboardPayloadValidator.TryValidateAndDescribe))
        {
            persistence.Configure(new AppSettings());
            var one=history.CreateCollection("One");var two=history.CreateCollection("Two");var three=history.CreateCollection("Three");
            history.Add(new ClipboardSnapshot(1,null,new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes("synthetic protected note\0")}}));
            var entry=history.Entries.Single();history.SetCollectionMembership(entry.Id,two.Id,true);
            int notifications=0;history.Changed+=()=>notifications++;
            Check(history.MoveCollection(three.Id,one.Id,false)&&notifications==1,"One change notification per collection move");
            Check(entry.CollectionIds.Single()==two.Id&&history.Entries.Single().Text=="synthetic protected note","Reorder preserves membership and note content");
            expected=history.Collections.Select(x=>x.Id).ToArray();await persistence.FlushAsync();
            Check(persistence.Error is null,"Collection order written without storage errors");
        }
        using(var restored=new MemoryHistoryStore())
        using(var persistence=new HistoryPersistence(restored,root,ClipboardPayloadValidator.TryValidateAndDescribe))
        {
            persistence.Configure(new AppSettings());await persistence.FlushAsync();
            Check(restored.Collections.Select(x=>x.Id).SequenceEqual(expected)&&restored.Entries.Count==1,"Collection order and protected note survive restart in session mode");
        }
        foreach(var collection in app.History.Collections.ToArray())app.History.DeleteCollection(collection.Id);
        app.History.Clear(true);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="SetWindowPos")]
    [return:System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool MoveTestWindow(nint handle,nint after,int left,int top,int width,int height,uint flags);
}
