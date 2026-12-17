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
    private static async Task CheckScreenshotComposition(App app)
    {
        int count=0;
        void Check(bool good,string label)
        {
            if(!good)throw new Exception(label);
            count++;Console.WriteLine("PASS "+label);
        }
        static BitmapSource Solid(int width,int height,Color color)
        {
            var bytes=new byte[width*height*4];
            for(int i=0;i<bytes.Length;i+=4){bytes[i]=color.B;bytes[i+1]=color.G;bytes[i+2]=color.R;bytes[i+3]=255;}
            var bitmap=BitmapSource.Create(width,height,96,96,PixelFormats.Bgra32,null,bytes,width*4);
            bitmap.Freeze();return bitmap;
        }
        static Color Sample(BitmapSource source,int x,int y)
        {
            byte[] bytes=new byte[4];
            source.CopyPixels(new Int32Rect(x,y,1,1),bytes,4,0);
            return Color.FromArgb(bytes[3],bytes[2],bytes[1],bytes[0]);
        }
        var baseImage=Solid(12,10,Colors.Blue);
        var pasted=Solid(4,4,Colors.Red);
        var document=new ScreenshotDocument(baseImage);
        document.Add(new(ScreenshotTool.Black,new Point(2,2),new Point(5,5),Colors.Black));
        var dragged=ScreenshotCanvas.ResizeBounds(new Rect(0,0,12,10),-1,-1,new Vector(-3,-2));
        Check(dragged==new Rect(-3,-2,15,12)&&document.ResizeCanvas(dragged),"Corner drag extends two canvas sides as one undoable action");
        var expanded=await document.RenderAsync(0,null,CancellationToken.None);
        Check(expanded.PixelWidth==15&&expanded.PixelHeight==12&&Sample(expanded,0,0)==Colors.White&&Sample(expanded,6,5)==Colors.Black,
            "Canvas expansion adds white and moves existing masks with their original pixels");
        Check(document.ResizeCanvas(new Rect(4,0,10,9)),"Shortening the canvas crops its source");
        Check(document.ResizeCanvas(new Rect(-4,0,14,9)),"Expanding after a crop changes the canvas again");
        var restoredFrame=await document.RenderAsync(0,null,CancellationToken.None);
        Check(Sample(restoredFrame,3,5)==Colors.White&&Sample(restoredFrame,6,5)==Colors.Black,
            "Expanding the canvas never reveals pixels removed by an earlier crop");
        Check(document.AddPastedImage(pasted,new Rect(-1,1,6,6)),"A positioned overlay is added to the same composition");
        var composed=await document.RenderAsync(0,null,CancellationToken.None);
        Check(composed.PixelWidth==15&&Sample(composed,0,0)==Colors.White&&Sample(composed,0,1)==Colors.Red&&
            Sample(composed,5,6)==Colors.Red&&Sample(composed,6,6)!=Colors.Red,
            "A positioned overlay expands the canvas and fills newly exposed space with white");
        document.Undo();document.Undo();
        Check(document.Width==10&&document.Height==9,"Undo restores the previous canvas dimensions");
        document.Redo();document.Redo();
        var redone=await document.RenderAsync(0,new Rect(0,0,7,8),CancellationToken.None);
        Check(document.Width==15&&redone.PixelWidth==7&&redone.PixelHeight==8&&Sample(redone,0,1)==Colors.Red,
            "Redo restores the overlay and OCR-style crops read the flattened composition");
        Check(!document.ResizeCanvas(new Rect(0,0,16000,16000)),"Canvas size stays within the raster budget");

        var portrait=new ScreenshotDocument(Solid(12,20,Colors.Blue));
        var landscape=Solid(20,12,Colors.Red);
        Check(portrait.AddPastedImage(landscape,new Rect(-4,4,20,12)),"A landscape screenshot fits over a portrait at its native size");
        var collage=await portrait.RenderAsync(0,null,CancellationToken.None);
        Check(collage.PixelWidth==20&&collage.PixelHeight==20&&Sample(collage,0,4)==Colors.Red&&Sample(collage,19,15)==Colors.Red&&
            Sample(collage,4,19)==Colors.Blue&&Sample(collage,15,19)==Colors.Blue&&Sample(collage,3,19)==Colors.White&&Sample(collage,16,19)==Colors.White,
            "Paste preserves the exact pixel dimensions of both screenshots and fills the empty corners");
        portrait.Undo();
        Check(portrait.Width==12&&portrait.Height==20,"Undo removes the pasted image and restores the previous canvas in one step");

        var bordered=new WriteableBitmap(landscape);
        const int trimWidth=12,trimHeight=8;
        var greenPixels=Pixels(Solid(trimWidth,trimHeight,Colors.Lime));
        var crop=new Int32Rect(4,2,trimWidth,trimHeight);
        bordered.WritePixels(crop,greenPixels,trimWidth*4,0);
        bordered.Freeze();
        Check(!portrait.AddPastedImage(bordered,new Rect(-4,4,20,12),new Int32Rect(12,3,10,5)),
            "A crop outside the original source pixels is rejected");
        Check(portrait.AddPastedImage(bordered,new Rect(-4,4,20,12),crop)&&portrait.Width==12&&portrait.Height==20,
            "Trimming the protruding parts of a paste preserves the original canvas size");
        var cropped=await portrait.RenderAsync(0,null,CancellationToken.None);
        Check(Sample(cropped,0,5)==Colors.Blue&&Sample(cropped,0,6)==Colors.Lime&&Sample(cropped,11,13)==Colors.Lime&&
            Sample(cropped,11,14)==Colors.Blue,"The crop preserves its exact native pixels and reveals the image underneath");
        portrait.Undo();
        var uncroppedCanvas=await portrait.RenderAsync(0,null,CancellationToken.None);
        Check(Sample(uncroppedCanvas,3,7)==Colors.Blue&&portrait.Width==12&&portrait.Height==20,
            "Undo removes the cropped paste in a single step");
        portrait.Redo();
        Check(Pixels(await portrait.RenderAsync(0,null,CancellationToken.None)).SequenceEqual(Pixels(cropped)),
            "Redo restores the cropped raster exactly");
        var scaledCrop=new ScreenshotDocument(Solid(12,20,Colors.Blue));
        Check(scaledCrop.AddPastedImage(bordered,new Rect(-6,2,40,24),crop)&&scaledCrop.Width==26&&scaledCrop.Height==22,
            "Only the visible part of a scaled paste can expand the canvas");
        var scaled=await scaledCrop.RenderAsync(0,null,CancellationToken.None);
        Check(Sample(scaled,1,8)==Colors.Blue&&Sample(scaled,2,8)==Colors.Lime&&Sample(scaled,25,8)==Colors.Lime&&
            Sample(scaled,25,5)==Colors.White,"The cropped source uses its scaled position and the canvas fills only the exposed area");

        var uiDocument=new ScreenshotDocument(Solid(240,160,Colors.Blue));
        var largePaste=Solid(320,100,Colors.Red);
        var copied=new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        int reads=0;
        var window=new ScreenshotWindow(uiDocument,app.Text,bytes=>{copied.TrySetResult(bytes.ToArray());return Task.FromResult(true);},
            _=>true,_=>Task.FromResult(false),_=>Task.CompletedTask,_=>Task.FromResult(false),()=>"Test editor",()=>true,
            _=>{reads++;return Task.FromResult<BitmapSource?>(largePaste);}){Left=20000,Top=20000,ShowActivated=false,ShowInTaskbar=false};
        window.Show();window.UpdateLayout();
        try
        {
            var boundsButton=Visuals<Button>(window).Single(b=>AutomationProperties.GetName(b)==app.Text["ShotCanvasBounds"]);
            boundsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(window.Viewport.CompositionBounds==new Rect(0,0,240,160),"Canvas bounds tool opens an editable outline");
            window.Viewport.SetComposition(new Rect(-8,0,248,160));
            var apply=Visuals<Button>(window).Single(b=>AutomationProperties.GetName(b)==app.Text["ShotDone"]);
            apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(uiDocument.Width==248&&window.Viewport.ImageWidth==248,"Applying canvas bounds updates the visible dimensions");
            Check(window.HandleEditorShortcut(Key.V,ModifierKeys.Control)&&reads==1&&window.Viewport.CompositionImage==largePaste&&
                window.Viewport.CompositionBounds==new Rect(-36,30,320,100),
                "Ctrl+V centers a larger image at its original resolution instead of scaling it to the canvas");
            Check(window.HandleEditorShortcut(Key.C,ModifierKeys.Control),"Ctrl+C invokes the existing screenshot copy action");
            var png=await copied.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Check(Lethen.Windows.ClipboardPayloadValidator.TryImage("PNG",png,out int width,out int height)&&width==320&&height==160&&uiDocument.Edits[^1].Tool==ScreenshotTool.PastedImage,
                "Ctrl+C copies the combined image including the expanded canvas");

            var canvas=window.Viewport;
            Button Find(string key)=>Visuals<Button>(window).Single(b=>AutomationProperties.GetName(b)==app.Text[key]);
            void Click(string key)=>Find(key).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            void Drag(Point a,Point b)
            {
                if(!canvas.BeginCompositionDrag(canvas.ImageToView(a)))throw new Exception("Could not grab crop handle");
                canvas.EndCompositionDrag(canvas.ImageToView(b));
            }
            window.HandleEditorShortcut(Key.Z,ModifierKeys.Control);
            window.HandleEditorShortcut(Key.V,ModifierKeys.Control);
            Click("ShotCrop");
            Check(canvas.EditingCompositionCrop&&uiDocument.Width==248,"Crop mode opens on the pending paste");
            Drag(new(-36,80),new(4,80));
            Click("Cancel");
            Check(!canvas.EditingCompositionCrop&&canvas.CompositionCrop is null&&canvas.CompositionImage==largePaste,
                "Canceling the crop restores the prior preview and keeps the pending paste");
            Click("ShotCrop");
            Drag(new(-36,80),new(4,80));
            Drag(new(284,80),new(244,80));
            Drag(new(124,30),new(124,40));
            Check(canvas.CompositionCrop==new Int32Rect(40,10,240,90)&&canvas.CompositionBounds==new Rect(-36,30,320,100),
                "Crop handles trim the source without changing scale or placement");
            Click("ShotApplyCrop");
            Check(!canvas.EditingCompositionCrop&&uiDocument.Edits.Count==1,
                "Applying the crop returns to placement without adding an undo step");
            Drag(new(120,70),new(122,73));
            Check(canvas.CompositionBounds==new Rect(-34,33,320,100)&&canvas.CompositionCrop==new Int32Rect(40,10,240,90),
                "Dragging the visible portion moves the trimmed paste without modifying its crop");
            Drag(new(6,43),new(18,47.5));
            Check(canvas.CompositionBounds==new Rect(-20,38,304,95)&&canvas.CompositionCrop==new Int32Rect(40,10,240,90),
                "Scaling from a cropped corner anchors the opposite visible corner and preserves the source crop");
            Click("ShotCrop");
            Drag(new(246,133),new(236.5,123.5));
            Check(canvas.CompositionCrop==new Int32Rect(40,10,230,80),"Reopening crop adjusts the existing selection by its corner");
            copied=new(TaskCreationOptions.RunContinuationsAsynchronously);
            window.HandleEditorShortcut(Key.C,ModifierKeys.Control);
            var croppedPng=await copied.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Check(Lethen.Windows.ClipboardPayloadValidator.TryImage("PNG",croppedPng,out width,out height)&&width==248&&height==160&&
                canvas.CompositionImage is null&&uiDocument.Edits.Count==2&&uiDocument.Edits[^1].ImageCrop==new Int32Rect(40,10,230,80),
                "Copy finishes a pending crop as one paste and keeps the current canvas size");
        }
        finally{window.Close();}
        Console.WriteLine($"SCREENSHOT_COMPOSITION_RESULT {count} checks passed; synthetic images and clipboard callbacks");
    }
}
