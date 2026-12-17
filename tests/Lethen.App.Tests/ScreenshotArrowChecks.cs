using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lethen.App;
using Lethen.App.Services;
using Lethen.App.Views;

internal static partial class Program
{
    private static async Task CheckScreenshotArrow(App app)
    {
        int count=0;
        void Check(bool condition,string label)
        {
            if(!condition)throw new Exception(label);
            count++;Console.WriteLine("PASS "+label);
        }
        static bool Close(Point a,Point b)=>(a-b).Length<.001;
        var source=ScreenshotFixture(240,160);
        var original=Pixels(source);
        var document=new ScreenshotDocument(source);
        var copied=new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var window=new ScreenshotWindow(document,app.Text,bytes=>{copied.TrySetResult(bytes.ToArray());return Task.FromResult(true);},
            _=>true,_=>Task.FromResult(false),_=>Task.CompletedTask,_=>Task.FromResult(false),()=>"Test editor",()=>true)
            {Left=20000,Top=20000,Width=780,Height=500,ShowActivated=false,ShowInTaskbar=false};
        window.Show();window.UpdateLayout();
        try
        {
            var canvas=window.Viewport;
            canvas.BeginStroke(new(10,10));
            Check(canvas.CompleteStroke(new(140,100),false) is null&&!canvas.HasShapeDraft&&!document.CanUndo,
                "Dragging before tool selection leaves the screenshot untouched");
            window.ChooseTool(ScreenshotTool.Arrow);
            window.UpdateLayout();
            void Draw(Point a,Point b){canvas.BeginStroke(a);canvas.CompleteStroke(b,false);}
            void Drag(Point a,Point b)
            {
                canvas.BeginSegmentDrag(canvas.ImageToView(a));
                canvas.EndSegmentDrag(canvas.ImageToView(b));
            }
            Draw(new(30,60),new(210,60));
            Check(canvas.SegmentPreview is {ArrowCurve:null}&&!document.CanUndo,"Creating an arrow starts a straight pending shape");
            Drag(new(210,60),new(210,90));
            Check(canvas.SegmentPreview is {ArrowCurve:null} resized&&Close(resized.End,new(210,90)),
                "The endpoint changes length and direction while the arrow is straight");
            Drag(new(120,75),new(120,80));
            var moved=canvas.SegmentPreview!;
            Check(Close(moved.Start,new(30,65))&&Close(moved.End,new(210,95)),"Dragging the shaft moves both endpoints");
            var straight=ScreenshotArrowCurve.Straight(moved.Start,moved.End);
            canvas.BeginSegmentDrag(canvas.ImageToView(straight.From));
            canvas.MoveSegmentDrag(canvas.ImageToView(new(80,10)));
            canvas.EndSegmentDrag(canvas.ImageToView(straight.From));
            Check(canvas.SegmentPreview!.ArrowCurve is null,"Returning a dragged control to its starting point restores the straight line");
            Drag(straight.From,new(80,10));
            Drag(straight.To,new(170,135));
            var slider=Visuals<Slider>(window).Single(control=>AutomationProperties.GetName(control)==app.Text["ShotThickness"]);
            slider.Value=5;
            var bent=canvas.SegmentPreview!;
            Check(bent.ArrowCurve is {} curve&&Close(curve.From,new(80,10))&&Close(curve.To,new(170,135))&&bent.Thickness==5,
                "Both Bézier controls and thickness can be changed independently before applying");
            var shaft=ScreenshotDocument.CreateSegmentGeometry(bent).Bounds;
            var direction=ScreenshotDocument.ArrowTipDirection(bent);
            Check(shaft.Top<60&&shaft.Bottom>95&&direction.X>0&&direction.Y<0,
                "The shaft bends both ways and the tip follows the final tangent");
            canvas.BeginSegmentDrag(canvas.ImageToView(new(20,140)));
            Check(!canvas.HasShapeDraft&&document.Edits.Count==1&&document.Edits[0]==bent,
                "A click outside commits the bent arrow as one operation");
            var painted=Pixels(await document.RenderAsync(0,null,CancellationToken.None));
            int pointWithoutGuide=(10*240+80)*4;
            Check(!painted.SequenceEqual(original)&&painted.AsSpan(pointWithoutGuide,4).SequenceEqual(original.AsSpan(pointWithoutGuide,4)),
                "The rendered arrow includes the curve but does not paint its control handles");
            window.HandleEditorShortcut(Key.Z,ModifierKeys.Control);
            Check(Pixels(await document.RenderAsync(0,null,CancellationToken.None)).SequenceEqual(original),
                "One undo restores the source");
            window.HandleEditorShortcut(Key.Y,ModifierKeys.Control);
            Check(Pixels(await document.RenderAsync(0,null,CancellationToken.None)).SequenceEqual(painted),"Redo restores the whole arrow");
            Draw(new(45,105),new(90,120));
            window.HandleEditorShortcut(Key.Z,ModifierKeys.Control);
            Check(!canvas.HasShapeDraft&&document.Edits.Count==1,"Undo first cancels the pending arrow without removing the applied one");
            Draw(new(40,130),new(105,145));
            Check(window.HandleEditorShortcut(Key.C,ModifierKeys.Control),"Copy uses the normal export command");
            var png=await copied.Task.WaitAsync(TimeSpan.FromSeconds(10));
            using var stream=new MemoryStream(png);
            var decoded=new PngBitmapDecoder(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames[0];
            var final=Pixels(await document.RenderAsync(0,null,CancellationToken.None));
            Check(document.Edits.Count==2&&canvas.SegmentPreview is null&&Pixels(decoded).SequenceEqual(final),
                "Copy applies a pending straight arrow and exports the final raster without guides");
        }
        finally{window.Close();}
        Console.WriteLine($"SCREENSHOT_ARROW_RESULT {count} checks passed; synthetic images and clipboard callbacks");
    }
}
