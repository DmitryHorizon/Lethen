using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Lethen.App;
using Lethen.App.Services;
using Lethen.App.Views;

internal static partial class Program
{
    private static async Task CheckScreenshotFocus(App app)
    {
        int count=0;
        void Check(bool condition,string label)
        {
            if(!condition)throw new Exception(label);
            count++;Console.WriteLine("PASS "+label);
        }
        const int width=240,height=160;
        var sourcePixels=new byte[width*height*4];
        for(int i=0;i<sourcePixels.Length;i+=4)
        {
            sourcePixels[i]=(byte)(i/4%2==0?60:140);
            sourcePixels[i+1]=160;
            sourcePixels[i+2]=220;
            sourcePixels[i+3]=255;
        }
        var bitmap=BitmapSource.Create(width,height,96,96,PixelFormats.Bgra32,null,sourcePixels,width*4);
        var doc=new ScreenshotDocument(bitmap);
        var window=new ScreenshotWindow(doc,app.Text,_=>Task.FromResult(false),_=>false,_=>Task.FromResult(false),
            _=>Task.CompletedTask,_=>Task.FromResult(false),()=>"Test editor",()=>true)
            {Left=20000,Top=20000,Width=780,Height=500,ShowActivated=false,ShowInTaskbar=false};
        window.Show();window.UpdateLayout();
        try
        {
            window.ChooseTool(ScreenshotTool.Focus);window.UpdateLayout();
            var canvas=window.Viewport;
            Slider Slider(string key)=>Visuals<Slider>(window).Single(slider=>AutomationProperties.GetName(slider)==app.Text[key]);
            var softness=Slider("ShotBlurEdge");
            var sliders=new[]{Slider("ShotBlur"),Slider("ShotSaturation"),Slider("ShotBrightness"),softness};
            Check(sliders.All(s=>s.ActualWidth>=60&&s.ActualHeight>0&&s.IsEnabled)&&softness.Minimum==2&&softness.Maximum==10,
                "All effect controls fit the compact editor and softness uses the established range");
            var widths=sliders.Select(s=>s.ActualWidth).ToArray();
            bool fullThumbs=true;
            foreach(double windowWidth in new[]{780,2560})
            {
                window.Width=windowWidth;
                foreach(var slider in sliders)
                {
                    double initial=slider.Value;
                    foreach(double limit in new[]{slider.Minimum,slider.Maximum})
                    {
                        slider.Value=limit;
                        window.UpdateLayout();
                        var track=(Track)slider.Template.FindName("PART_Track",slider);
                        var ellipse=Visuals<Ellipse>(track.Thumb).Single();
                        var bounds=ellipse.TransformToAncestor(slider).TransformBounds(new Rect(ellipse.RenderSize));
                        fullThumbs&=bounds.Width==14&&bounds.Height==14&&bounds.Left>=-.5&&bounds.Top>=0&&
                            bounds.Right<=slider.ActualWidth+.5&&bounds.Bottom<=slider.ActualHeight&&
                            (limit==slider.Minimum?Math.Abs(bounds.Left)<.5:Math.Abs(bounds.Right-slider.ActualWidth)<.5);
                    }
                    slider.Value=initial;
                }
                Check(sliders.Select(s=>s.ActualWidth).SequenceEqual(widths)&&widths.All(w=>w is >=90 and <=115),
                    $"The compact slider tracks keep their width at {windowWidth} DIP");
            }
            Check(fullThumbs,"Both ends of every track contain the full thumb without clipping");
            window.Width=780;window.UpdateLayout();
            void Draw(){canvas.BeginStroke(new Point(66,48));canvas.CompleteStroke(new Point(154,108),false);}
            void Drag(Point a,Point b){canvas.BeginRectangleDrag(canvas.ImageToView(a));canvas.EndRectangleDrag(canvas.ImageToView(b));}
            Draw();
            Check(canvas.IsEnabled&&canvas.RectangleBounds==new Rect(66,48,88,60)&&!doc.CanUndo,
                "A new spotlight is editable on the active canvas");
            Drag(new(110,78),new(120,82));
            Drag(new(164,112),new(174,122));
            Check(canvas.RectangleBounds==new Rect(76,52,98,70),"Spotlight moves and resizes using the shared selection handles");

            sliders[0].Value=5;sliders[1].Value=0;sliders[2].Value=-7;softness.Value=10;
            var edit=canvas.RectanglePreview!;
            Check(edit.Tool==ScreenshotTool.Focus&&edit.Blur==16&&edit.Saturation==0&&edit.Brightness==-.7&&edit.BlurEdge==10,
                "All settings apply together to the live effect");
            byte[] soft=Pixels(await doc.RenderAsync(0,null,CancellationToken.None,edit));
            byte[] narrow=Pixels(await doc.RenderAsync(0,null,CancellationToken.None,edit with{BlurEdge=2}));
            byte[] hard=Pixels(await doc.RenderAsync(0,null,CancellationToken.None,edit with{BlurEdge=0}));
            int Pixel(int x,int y)=>(y*width+x)*4;
            int Red(byte[] raster,int x,int y)=>raster[Pixel(x,y)+2];
            bool inside=true;
            for(int y=52;y<122;y++)
            for(int x=76;x<174;x++)
                inside&=soft.AsSpan(Pixel(x,y),4).SequenceEqual(sourcePixels.AsSpan(Pixel(x,y),4));
            Check(inside&&Red(soft,75,80)>=218&&Red(soft,68,80)<Red(soft,74,80)&&
                Red(soft,60,80)>Red(narrow,60,80)&&Red(soft,48,80)==Red(hard,48,80),
                "The selection stays pixel-identical while the outside fades gradually toward the full effect");
            Check(Red(soft,68,45)<Red(soft,68,52)&&Red(soft,30,80)==soft[Pixel(30,80)]&&
                soft.AsSpan(Pixel(30,80),4).SequenceEqual(soft.AsSpan(Pixel(31,80),4)),
                "The fade rounds the corner and the distant background receives blur and desaturation");
            canvas.BeginRectangleDrag(canvas.ImageToView(new Point(200,135)));
            Check(doc.Edits.Count==1&&!canvas.HasShapeDraft&&doc.Edits[0]==edit,"Clicking outside applies the spotlight in one operation");
            Check(Pixels(await doc.RenderAsync(0,null,CancellationToken.None)).SequenceEqual(soft),
                "Applied output matches the live preview at full resolution");
            Draw();window.HandleEditorShortcut(Key.Z,ModifierKeys.Control);
            Check(!canvas.HasShapeDraft&&doc.Edits.Count==1,"Undo cancels a pending frame before changing history");
            window.HandleEditorShortcut(Key.Z,ModifierKeys.Control);
            Check(Pixels(await doc.RenderAsync(0,null,CancellationToken.None)).SequenceEqual(sourcePixels),
                "One undo removes the complete applied effect");
        }
        finally{window.Close();}
        Console.WriteLine($"SCREENSHOT_FOCUS_RESULT {count} checks passed; synthetic images only");
    }
}
