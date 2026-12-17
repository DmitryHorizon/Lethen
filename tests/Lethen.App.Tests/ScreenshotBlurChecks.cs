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
    private static async Task CheckScreenshotBlur(App app)
    {
        int count=0;
        void Check(bool condition,string label)
        {
            if(!condition)throw new Exception(label);
            count++;Console.WriteLine("PASS "+label);
        }

        const int width=240,height=160;
        var pixels=new byte[width*height*4];
        for(int y=0;y<height;y++)
        for(int x=0;x<width;x++)
        {
            int offset=(y*width+x)*4;
            pixels[offset]=pixels[offset+1]=pixels[offset+2]=(byte)(x%2*255);
            pixels[offset+3]=255;
        }
        var source=BitmapSource.Create(width,height,96,96,PixelFormats.Bgra32,null,pixels,width*4);
        var document=new ScreenshotDocument(source);
        var copied=new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var window=new ScreenshotWindow(document,app.Text,bytes=>{copied.TrySetResult(bytes.ToArray());return Task.FromResult(true);},
            _=>true,_=>Task.FromResult(false),_=>Task.CompletedTask,_=>Task.FromResult(false),()=>"Test editor",()=>true)
            {Left=20000,Top=20000,Width=780,Height=500,ShowActivated=false,ShowInTaskbar=false};
        window.Show();window.UpdateLayout();
        try
        {
            window.ChooseTool(ScreenshotTool.Blur);
            var canvas=window.Viewport;
            void Draw(Point a,Point b){canvas.BeginStroke(a);canvas.CompleteStroke(b,false);}
            void Drag(Point a,Point b)
            {
                canvas.BeginRectangleDrag(canvas.ImageToView(a));
                canvas.EndRectangleDrag(canvas.ImageToView(b));
            }
            Draw(new(40,30),new(160,100));
            Check(canvas.RectangleBounds==new Rect(40,30,120,70)&&!document.CanUndo,
                "Drawing creates an adjustable selection without updating the edit history");
            Drag(new(100,65),new(110,75));
            Check(canvas.RectangleBounds==new Rect(50,40,120,70),"Dragging inside translates the selection");
            Drag(new(50,40),new(40,34));
            Check(canvas.RectangleBounds==new Rect(40,34,130,76),"Dragging a corner updates both sides");
            Drag(new(170,72),new(180,72));
            Check(canvas.RectangleBounds==new Rect(40,34,140,76),"Dragging an edge only updates its axis");
            Drag(new(110,72),new(-300,72));
            Check(canvas.RectangleBounds==new Rect(0,34,140,76),"Moving a selection stops at the image boundary");
            Drag(new(70,72),new(110,72));
            Drag(new(110,34),new(110,-20));
            Check(canvas.RectangleBounds==new Rect(40,0,140,110),"Resizing a selection stops at the image boundary");
            Drag(new(110,0),new(110,34));

            var slider=Visuals<Slider>(window).Single(control=>AutomationProperties.GetName(control)==app.Text["ShotBlurEdge"]);
            Check(slider.Minimum==2&&slider.Maximum==10&&slider.IsSnapToTickEnabled,
                "Edge softness is a separate integer setting from 2 through 10");
            slider.Value=10;
            var preview=canvas.RectanglePreview!;
            Check(preview.BlurEdge==10&&preview.Blur==8&&preview.Area==new Rect(40,34,140,76),"The pending effect uses the edited geometry and settings");
            var feathered=Pixels(await document.RenderAsync(0,null,CancellationToken.None,preview));
            var narrow=Pixels(await document.RenderAsync(0,null,CancellationToken.None,preview with{BlurEdge=2}));
            var hard=Pixels(await document.RenderAsync(0,null,CancellationToken.None,preview with{BlurEdge=0}));
            int Sample(byte[] raster,int x,int y)=>raster[(y*width+x)*4];
            Check(Sample(feathered,38,60)==0&&Sample(feathered,180,60)==0&&Sample(feathered,40,60)<6&&
                Sample(feathered,44,60)>Sample(feathered,42,60)&&Sample(narrow,44,60)==Sample(hard,44,60)&&
                Sample(feathered,54,60)<Sample(hard,54,60)*.75&&Sample(feathered,68,60)==Sample(hard,68,60)&&Sample(hard,68,60)>100,
                "Maximum softness spreads over more than ten pixels while preserving the outer pixels and full-strength center");
            Check(Sample(feathered,54,48)<Sample(feathered,54,60),"The two edges blend together smoothly at the corners");

            canvas.BeginRectangleDrag(canvas.ImageToView(new(210,120)));
            Check(canvas.RectangleBounds is null&&document.Edits.Count==1&&document.Edits[0]==preview,
                "Clicking outside applies the edited selection exactly once");
            window.HandleEditorShortcut(Key.Z,ModifierKeys.Control);
            Check(!document.CanUndo&&Pixels(await document.RenderAsync(0,null,CancellationToken.None)).SequenceEqual(pixels),
                "Undo restores the original raster in one step");
            window.HandleEditorShortcut(Key.Y,ModifierKeys.Control);
            Check(Pixels(await document.RenderAsync(0,null,CancellationToken.None)).SequenceEqual(feathered),
                "Redo restores the rendered preview exactly");
            Draw(new(20,20),new(35,40));
            window.HandleEditorShortcut(Key.Z,ModifierKeys.Control);
            Check(canvas.RectangleBounds is null&&document.Edits.Count==1,"Undo cancels an unconfirmed selection before changing history");
            Draw(new(190,40),new(230,80));
            Check(window.HandleEditorShortcut(Key.C,ModifierKeys.Control),"Ctrl+C uses the normal export route");
            var png=await copied.Task.WaitAsync(TimeSpan.FromSeconds(10));
            using var stream=new MemoryStream(png);
            var decoded=new PngBitmapDecoder(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames[0];
            var final=Pixels(await document.RenderAsync(0,null,CancellationToken.None));
            Check(document.Edits.Count==2&&canvas.RectangleBounds is null&&
                Pixels(decoded).SequenceEqual(final),
                "Copy applies the pending blur and exports the final raster");

            window.ChooseTool(ScreenshotTool.Black);
            Draw(new(10,20),new(40,50));
            Drag(new(25,35),new(27,45));
            Drag(new(12,30),new(6,28));
            Check(canvas.RectanglePreview is {Tool:ScreenshotTool.Black} black&&black.Area==new Rect(6,28,36,32)&&document.Edits.Count==2,
                "Black fill shares the adjustable selection and does not commit during dragging");
            canvas.BeginRectangleDrag(canvas.ImageToView(new(5,95)));
            var blackPixels=Pixels(await document.RenderAsync(0,null,CancellationToken.None));
            Check(document.Edits.Count==3&&document.Edits[^1].Tool==ScreenshotTool.Black&&
                Sample(blackPixels,7,45)==0&&Sample(blackPixels,5,45)==255,
                "The final black fill uses the adjusted frame and preserves pixels outside it");

            window.ChooseTool(ScreenshotTool.Pixelate);
            Draw(new(12,85),new(32,110));
            Drag(new(32,97.5),new(37,97.5));
            var blockSlider=Visuals<Slider>(window).Single(control=>AutomationProperties.GetName(control)==app.Text["ShotPixelSize"]);
            blockSlider.Value=8;
            Check(canvas.RectanglePreview is {Tool:ScreenshotTool.Pixelate,PixelSize:8} pixelate&&pixelate.Area==new Rect(12,85,25,25),
                "Pixelation shares the frame and accepts block-size changes before applying");
            canvas.BeginRectangleDrag(canvas.ImageToView(new(5,120)));
            var blockPixels=Pixels(await document.RenderAsync(0,null,CancellationToken.None));
            Check(document.Edits.Count==4&&Sample(blockPixels,12,90)==127&&Sample(blockPixels,35,90)==127&&Sample(blockPixels,37,90)==255,
                "Applying pixelation uses the adjusted bounds and selected block size");
            window.HandleEditorShortcut(Key.Z,ModifierKeys.Control);
            Check(Pixels(await document.RenderAsync(0,null,CancellationToken.None)).SequenceEqual(blackPixels),
                "One undo removes the final pixelation and keeps the previous mask");
        }
        finally{window.Close();}
        Console.WriteLine($"SCREENSHOT_BLUR_RESULT {count} checks passed; synthetic images and clipboard callbacks");
    }
}
