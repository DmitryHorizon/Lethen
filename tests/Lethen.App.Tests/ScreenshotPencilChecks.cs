using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Lethen.App;
using Lethen.App.Services;
using Lethen.App.Views;

internal static partial class Program
{
    private static async Task CheckScreenshotPencil(App app)
    {
        int count=0;
        void Check(bool condition,string label)
        {
            if(!condition)throw new Exception(label);
            count++;Console.WriteLine("PASS "+label);
        }
        await CheckMarkerSmoothing(Check);

        var document=new ScreenshotDocument(ScreenshotFixture(240,160));
        var window=new ScreenshotWindow(document,app.Text,_=>Task.FromResult(true),_=>true,
            _=>Task.FromResult(false),_=>Task.CompletedTask,_=>Task.FromResult(false),()=>"Test editor",()=>true)
            {Left=20000,Top=20000,Width=780,Height=500,ShowActivated=false,ShowInTaskbar=false};
        window.Show();window.UpdateLayout();
        Button Button(string key)=>Visuals<Button>(window).Single(button=>AutomationProperties.GetName(button)==app.Text[key]);
        void Click(Button button)=>button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        try
        {
            var mask=Button("ShotMask");Click(mask);
            var labels=mask.ContextMenu.Items.OfType<MenuItem>().Select(AutomationProperties.GetName).ToArray();
            Check(labels.SequenceEqual(new[]{app.Text["ShotBlack"],app.Text["ShotPixel"],app.Text["ShotBlur"]}),
                "Mask menu contains exactly the three rectangular tools");
            mask.ContextMenu.IsOpen=false;
            var marks=Button("ShotMarks");Click(marks);
            marks.ContextMenu.Items.OfType<MenuItem>().Single(item=>AutomationProperties.GetName(item)==app.Text["ShotPencil"])
                .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            marks.ContextMenu.IsOpen=false;window.UpdateLayout();
            Check(window.SelectedTool==ScreenshotTool.Pencil&&window.Viewport.ActualHeight>100,"Pencil opens from the Marks menu at compact size");
            int originalThickness=(int)window.Viewport.Template.Thickness;
            var slider=Visuals<Slider>(window).Single(control=>AutomationProperties.GetName(control)==app.Text["ShotThickness"]);
            slider.Value=7;
            var palette=window.CreateColorPicker((_,_)=>Colors.Magenta);
            palette.Left=20000;palette.Top=20000;palette.WindowStartupLocation=WindowStartupLocation.Manual;palette.ShowActivated=false;
            palette.Show();palette.UpdateLayout();
            try{Click(Visuals<Button>(palette).Single(button=>Equals(button.Content,app.Text["AccentCustom"])));}
            finally{if(palette.IsVisible)palette.Close();}
            Check(window.Viewport.Template.Thickness==7&&window.Viewport.Template.Color==Colors.Magenta&&originalThickness!=7,
                "Pencil uses its own thickness and the standard custom color control");
            window.ChooseTool(ScreenshotTool.Arrow);
            Check(window.Viewport.Template.Thickness==3&&window.Viewport.Template.Color!=Colors.Magenta,"The Pencil settings do not change arrow settings");
            window.ChooseTool(ScreenshotTool.Pencil);
            var points=Enumerable.Range(0,71).Select(i=>new Point(20+i*2,i is 0 or 70?50:50+(i%2==0?4:-4))).ToArray();
            var canvas=window.Viewport;
            canvas.BeginStroke(points[0]);
            foreach(var point in points.Skip(1))canvas.UpdateStroke(point,true);
            var stroke=canvas.CompleteStroke(points[^1],true)!;
            Check(stroke.Points is {Length:>2}&&stroke.Points[^1]==points[^1]&&ScreenshotDocument.CreateFreehandGeometry(stroke).Bounds.Height<2,
                "Pencil smooths the captured freehand path and stays freehand when Shift is held");
            var before=Pixels(await document.RenderAsync(0,null,CancellationToken.None));
            var commit=typeof(ScreenshotWindow).GetMethod("Commit",BindingFlags.Instance|BindingFlags.NonPublic)!;
            commit.Invoke(window,[stroke]);
            var painted=Pixels(await document.RenderAsync(0,null,CancellationToken.None));
            int sample=(50*240+90)*4;
            Check(document.Edits.Count==1&&painted.AsSpan(sample,4).SequenceEqual(new byte[]{255,0,255,255}),
                "The entire freehand gesture commits once and paints in the chosen opaque color");
            Check(window.HandleEditorShortcut(Key.Z,ModifierKeys.Control),"Ctrl+Z cancels the Pencil stroke");
            var undone=Pixels(await document.RenderAsync(0,null,CancellationToken.None));
            Check(undone.SequenceEqual(before),"Undo restores the original raster without stroke remnants");
            window.HandleEditorShortcut(Key.Y,ModifierKeys.Control);
            var redone=Pixels(await document.RenderAsync(0,null,CancellationToken.None));
            Check(redone.SequenceEqual(painted),"Redo restores the smoothed Pencil stroke exactly");
        }
        finally{window.Close();}
        Console.WriteLine($"SCREENSHOT_PENCIL_RESULT {count} checks passed; synthetic images and clipboard callbacks");
    }
}
