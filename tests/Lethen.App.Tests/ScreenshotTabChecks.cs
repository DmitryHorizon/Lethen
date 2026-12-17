using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Lethen.App;
using Lethen.App.Services;
using Lethen.App.Views;

internal static partial class Program
{
    private static async Task CheckScreenshotTabs(App app)
    {
        int checks=0, firstInserts=0, secondInserts=0, prompts=0;
        bool discard=false;
        void Check(bool pass,string label)
        {
            if(!pass)throw new Exception(label);
            checks++;Console.WriteLine("PASS "+label);
        }
        var first=new ScreenshotDocument(ScreenshotFixture(240,160));
        var second=new ScreenshotDocument(ScreenshotFixture(160,100));
        var edit=new ScreenshotEdit(ScreenshotTool.Line,new(10,10),new(30,30),Colors.Red);
        var window=new ScreenshotWindow(first,app.Text,_=>Task.FromResult(true),_=>true,
            _=>{firstInserts++;return Task.FromResult(true);},_=>Task.CompletedTask,_=>Task.FromResult(false),()=>"Test editor",
            ()=>{prompts++;return discard;}){Left=20000,Top=20000,ShowActivated=false,ShowInTaskbar=false};
        window.Show();window.UpdateLayout();
        Button[] TabButtons() => Visuals<Button>(window).Where(b=>b.Content is TextBlock text&&text.Text.StartsWith("Lethen ",StringComparison.Ordinal)).ToArray();
        Button[] CloseButtons() => Visuals<Button>(window).Where(b=>AutomationProperties.GetName(b).StartsWith(app.Text["ShotCloseTab"]+":",StringComparison.Ordinal)).ToArray();
        void Click(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        try
        {
            var canvas=window.Viewport;
            canvas.BeginPan(new Point(10,10));canvas.EndPan();
            Check(window.SelectedTool==ScreenshotTool.None&&canvas.Cursor==Cursors.Arrow,"First capture and pan leave the pointer neutral");
            window.ChooseTool(ScreenshotTool.Arrow);
            var commit=typeof(ScreenshotWindow).GetMethod("Commit",BindingFlags.Instance|BindingFlags.NonPublic)!;
            commit.Invoke(window,[edit]);
            window.AddCapture(second,_=>Task.FromResult(true),_=>true,
                _=>{secondInserts++;return Task.FromResult(true);},_=>Task.CompletedTask);
            window.UpdateLayout();
            Check(window.SelectedTool==ScreenshotTool.None&&canvas.Template.Tool==ScreenshotTool.None&&canvas.Cursor==Cursors.Arrow,"New tab starts neutral despite previous markup");
            Check(window.Viewport.ImageWidth==160&&TabButtons().Length==2,"New capture selects a separate tab in the same window");
            commit.Invoke(window,[edit]);
            Check(window.HandleEditorShortcut(Key.Z,ModifierKeys.Control)&&second.CanRedo&&first.CanUndo,"Undo acts only on the active tab");
            Click(TabButtons()[0]);
            Check(window.SelectedTool==ScreenshotTool.Arrow&&canvas.Cursor==Cursors.Cross,"Previous tab keeps explicit tool choice");
            Check(window.Viewport.ImageWidth==240&&first.CanUndo,"First tab keeps its screenshot and changes");
            Check(typeof(ScreenshotCanvas).GetField("_image",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(window.Viewport) is null,
                "Switching back to an edited tab does not expose the unedited source while rendering");
            Click(CloseButtons()[0]);
            Check(prompts==1&&TabButtons().Length==2,"Canceling discard keeps the edited tab open");
            Check(!window.ApproveApplicationExit()&&prompts==2,"Canceling discard prevents application exit");
            Click(TabButtons()[1]);
            Check(window.HandleEditorShortcut(Key.Y,ModifierKeys.Control)&&second.CanUndo,"Second tab keeps its redo stack across switching");
            var export=typeof(ScreenshotWindow).GetMethod("ExportAsync",BindingFlags.Instance|BindingFlags.NonPublic)!;
            await (Task)export.Invoke(window,["insert"])!;
            Check(secondInserts==1&&firstInserts==0&&window.IsVisible&&window.Viewport.ImageWidth==240&&prompts==2,
                "Insert uses the active tab destination and closes only that tab without a discard prompt");
            await (Task)export.Invoke(window,["copy"])!;
            Check(window.ApproveApplicationExit()&&prompts==2,"Copying the edited screenshot clears its discard prompt");
        }
        finally{discard=true;window.Close();}
        var layout=new ScreenshotWindow(new ScreenshotDocument(first.Source),app.Text,_=>Task.FromResult(true),_=>true,
            _=>Task.FromResult(true),_=>Task.CompletedTask,_=>Task.FromResult(false),()=>"Test editor",()=>true)
            {Left=20000,Top=20000,Width=780,Height=500,ShowActivated=false,ShowInTaskbar=false};
        layout.Show();
        try
        {
            layout.UpdateLayout();
            var overflow=Visuals<Button>(layout).Single(b=>AutomationProperties.GetName(b)==app.Text["ShotHiddenTabs"]);
            Check(overflow.Visibility==Visibility.Collapsed,"Overflow button is hidden when all tabs fit");
            for(int i=0;i<9;i++)layout.AddCapture(new ScreenshotDocument(ScreenshotFixture(40+i,30)),
                _=>Task.FromResult(true),_=>true,_=>Task.FromResult(true),_=>Task.CompletedTask);
            layout.UpdateLayout();
            Button[] CloseIn(DependencyObject root)=>Visuals<Button>(root).Where(b=>AutomationProperties.GetName(b).StartsWith(app.Text["ShotCloseTab"]+":",StringComparison.Ordinal)).ToArray();
            var popup=(Popup)typeof(ScreenshotWindow).GetField("_overflowPopup",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(layout)!;
            Check(overflow.Visibility==Visibility.Visible&&layout.Viewport.ActualHeight>100&&!Visuals<ScrollViewer>(layout).Any(),
                "At minimum size overflow uses a menu without a scrollbar on the tab strip");
            var mainButtons=CloseIn(layout);
            Check(mainButtons.Length is >0 and <10 && mainButtons.All(button=>button.ActualWidth>=24&&button.Parent is Grid {Parent:Border}),
                "Every visible close control is inside its tab and stays usable");
            var activeSurface=(Border)((Grid)mainButtons[^1].Parent).Parent;
            Check(activeSurface.Tag is true&&layout.Viewport.ImageWidth==48&&Equals(activeSurface.Background,layout.FindResource("Surface")),
                "The latest capture remains visibly selected even when the tab strip is full");
            var strip=(FrameworkElement)activeSurface.Parent;
            var activeClose=mainButtons[^1];
            Check(activeClose.TranslatePoint(new Point(activeClose.ActualWidth,0),strip).X<=strip.ActualWidth,
                "The final close control fits within the visible strip, including gaps between tabs");
            Click(overflow);await Task.Delay(50);
            var popupButtons=CloseIn(popup.Child);
            Check(popup.IsOpen&&popupButtons.Length+mainButtons.Length==10,"The popup lists only tabs omitted from the strip");
            popupButtons[0].RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Middle){RoutedEvent=Mouse.PreviewMouseDownEvent});
            Check(popup.IsOpen&&CloseIn(popup.Child).Length==popupButtons.Length-1,"Middle click closes a hidden tab without dismissing the remaining list");
            var hiddenTitle=Visuals<Button>(popup.Child).First(b=>b.Content is TextBlock text&&text.Text.StartsWith("Lethen ",StringComparison.Ordinal));
            Click(hiddenTitle);
            Check(!popup.IsOpen&&layout.Viewport.ImageWidth!=48&&CloseIn(layout).Any(b=>((Border)((Grid)b.Parent).Parent).Tag is true),
                "Selecting a hidden screenshot brings its active tab onto the strip");
            layout.Width=1650;layout.UpdateLayout();
            Check(overflow.Visibility==Visibility.Collapsed&&CloseIn(layout).Length==9,"Increasing width restores the hidden tabs to the strip");
        }
        finally{layout.Close();}
        Console.WriteLine($"SCREENSHOT_TABS_RESULT {checks} checks passed; synthetic images and transfer callbacks");
    }
}
