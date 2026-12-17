using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lethen.Windows;

namespace Lethen.App.Services;

internal enum ScreenshotTool { Arrow, Frame, Line, Marker, Black, Pixelate, Blur, Focus, Ocr, CanvasBounds, PastedImage, Text, Step, Pencil, None }
internal enum ScreenshotStroke { Solid, Dashed, Dotted }
internal sealed record ScreenshotEdit(ScreenshotTool Tool, Point Start, Point End, Color Color, double Thickness=3,
    double Blur=0, double Saturation=1, double Brightness=0, double PixelSize=20, Point[]? Points=null, BitmapSource? Image=null, Rect? ExpandedCanvas=null,
    ScreenshotText? Text=null,int AnnotationTarget=-1,ScreenshotStep? Step=null,double BlurEdge=0,ScreenshotArrowCurve? ArrowCurve=null,
    Int32Rect? ImageCrop=null,ScreenshotStroke Stroke=ScreenshotStroke.Solid)
{
    public Rect Area=>new(Start,End);
    public Rect? ResultingCanvas=>Tool==ScreenshotTool.CanvasBounds?Area:ExpandedCanvas;
}

/// <summary>One immutable source and bounded vector commands; undo never duplicates the image.</summary>
internal sealed partial class ScreenshotDocument
{
    public const int MaximumPixels=32_000_000;
    public const int MaximumEdits=100;
    private readonly List<ScreenshotEdit> _edits=[];
    private readonly Stack<ScreenshotEdit> _redo=new();
    private readonly SemaphoreSlim _renderGate=new(1,1);
    internal BitmapSource Source {get;}
    private Rect? CanvasBounds=>_edits.FindLast(edit=>edit.ResultingCanvas is not null)?.ResultingCanvas;
    public int Width=>(int?)CanvasBounds?.Width??Source.PixelWidth;
    public int Height=>(int?)CanvasBounds?.Height??Source.PixelHeight;
    public long RetainedPixels=>(long)Source.PixelWidth*Source.PixelHeight+_edits.Concat(_redo).Sum(edit=>(long)(edit.Image?.PixelWidth??0)*(edit.Image?.PixelHeight??0));
    public bool CanUndo=>_edits.Count>0;
    public bool CanRedo=>_redo.Count>0;
    internal IReadOnlyList<ScreenshotEdit> Edits=>_edits;
    public ScreenshotDocument(BitmapSource source)
    {
        if(source.PixelWidth<2||source.PixelHeight<2||(long)source.PixelWidth*source.PixelHeight>MaximumPixels)throw new InvalidDataException("ShotTooLarge");
        if(!source.IsFrozen)source.Freeze();Source=source;
    }
    public bool Add(ScreenshotEdit edit)
    {
        if(_edits.Count>=MaximumEdits)return false;
        if(!double.IsFinite(edit.Start.X)||!double.IsFinite(edit.Start.Y)||!double.IsFinite(edit.End.X)||!double.IsFinite(edit.End.Y))return false;
        if(edit.Start.X<0||edit.Start.Y<0||edit.End.X>Width||edit.End.Y>Height||edit.End.X<0||edit.End.Y<0||edit.Start.X>Width||edit.Start.Y>Height)return false;
        if(edit.Tool is ScreenshotTool.Ocr or ScreenshotTool.CanvasBounds or ScreenshotTool.PastedImage or ScreenshotTool.Text or ScreenshotTool.Step||edit.Points?.Length>4096)return false;
        if(edit.ArrowCurve is {} curve&&(edit.Tool!=ScreenshotTool.Arrow||!ValidArrowControl(curve.From)||!ValidArrowControl(curve.To)))return false;
        _edits.Add(edit with{Thickness=Math.Clamp(edit.Thickness,1,60),Blur=Math.Clamp(edit.Blur,0,32),BlurEdge=Math.Clamp(edit.BlurEdge,0,10),Saturation=Math.Clamp(edit.Saturation,0,1),Brightness=Math.Clamp(edit.Brightness,-1,1),PixelSize=Math.Clamp(edit.PixelSize,4,80),Points=edit.Points?.ToArray(),Image=null,ExpandedCanvas=null,Text=null,AnnotationTarget=-1,Step=null,ImageCrop=null});_redo.Clear();return true;
    }
    public bool ResizeCanvas(Rect bounds)
    {
        if(!ValidCanvasBounds(bounds)||bounds==new Rect(0,0,Width,Height)||_edits.Count>=MaximumEdits)return false;
        return AddComposition(new(ScreenshotTool.CanvasBounds,bounds.TopLeft,bounds.BottomRight,Colors.White));
    }
    internal static bool ValidCanvasBounds(Rect bounds) => !bounds.IsEmpty &&
        double.IsFinite(bounds.X) && double.IsFinite(bounds.Y) && Math.Abs(bounds.X)<=16384 && Math.Abs(bounds.Y)<=16384 &&
        bounds.Width is >=2 and <=16384 && bounds.Height is >=2 and <=16384 && bounds.Width*bounds.Height<=MaximumPixels &&
        bounds.X==Math.Round(bounds.X) && bounds.Y==Math.Round(bounds.Y) && bounds.Width==Math.Round(bounds.Width) && bounds.Height==Math.Round(bounds.Height);

    public bool AddPastedImage(BitmapSource image,Rect bounds,Int32Rect? crop=null)
    {
        var canvas=new Rect(0,0,Width,Height);
        if(!ValidCanvasBounds(bounds)||_edits.Count>=MaximumEdits||
            !image.IsFrozen||RetainedPixels+(long)image.PixelWidth*image.PixelHeight>96_000_000)return false;
        if(crop is {} inset&&(inset.X<0||inset.Y<0||inset.Width<2||inset.Height<2||
            inset.X>image.PixelWidth-inset.Width||inset.Y>image.PixelHeight-inset.Height))return false;
        var expanded=PastedCanvasBounds(canvas,VisiblePastedBounds(image,bounds,crop));
        if(expanded!=canvas&&!ValidCanvasBounds(expanded))return false;
        // Paste and any required expansion are one command in the undo history.
        return AddComposition(new(ScreenshotTool.PastedImage,bounds.TopLeft,bounds.BottomRight,Colors.Transparent,
            Image:image,ExpandedCanvas:expanded==canvas?null:expanded,ImageCrop:crop));
    }
    private bool AddComposition(ScreenshotEdit edit){_edits.Add(edit);_redo.Clear();return true;}
    public void Undo(){if(_edits.Count>0){_redo.Push(_edits[^1]);_edits.RemoveAt(_edits.Count-1);}}
    public void Redo(){if(_redo.Count>0)_edits.Add(_redo.Pop());}
    public Rect Clip(Rect area)=>Rect.Intersect(area,new Rect(0,0,Width,Height));
    public async Task<BitmapSource> RenderAsync(int maximumEdge,Rect? crop,CancellationToken token,ScreenshotEdit? preview=null)
    {
        var edits=preview is null?_edits.ToArray():_edits.Append(preview).ToArray();var region=Clip(crop??new Rect(0,0,Width,Height));
        if(region.IsEmpty||region.Width<1||region.Height<1)throw new InvalidDataException("ShotEmptyArea");
        await _renderGate.WaitAsync(token).ConfigureAwait(false);
        try{return await StaRender.Run(()=>Render(edits,maximumEdge,region,token),token).ConfigureAwait(false);}
        finally{_renderGate.Release();}
    }
    private BitmapSource Render(ScreenshotEdit[] edits,int edge,Rect region,CancellationToken token)
    {
        // Render the full composition before cropping: masks and previous effects remain authoritative.
        double longest=Math.Max(Source.PixelWidth,Source.PixelHeight);
        foreach(var edit in edits)if(edit.ResultingCanvas is {} bounds)longest=Math.Max(longest,Math.Max(bounds.Width,bounds.Height));
        double scale=edge<=0?1:Math.Min(1,edge/longest);
        int ScaleSize(double value)=>Math.Max(1,(int)Math.Ceiling(value*scale));
        int w=ScaleSize(Source.PixelWidth),h=ScaleSize(Source.PixelHeight);
        BitmapSource current=Rasterize(Source,w,h);
        var annotations=new List<ScreenshotEdit>();
        void FlushAnnotations()
        {
            if(annotations.Count==0)return;
            var visual=new DrawingVisual();using(var dc=visual.RenderOpen()){
                dc.DrawImage(current,new Rect(0,0,w,h));dc.PushTransform(new ScaleTransform(scale,scale));foreach(var item in annotations){token.ThrowIfCancellationRequested();DrawAnnotation(dc,item);}dc.Pop();
            }
            var target=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);target.Render(visual);target.Freeze();current=target;annotations.Clear();
        }
        var annotationUpdates=LatestAnnotationUpdates(edits);
        for(int index=0;index<edits.Length;index++)
        {
            token.ThrowIfCancellationRequested();
            var edit=edits[index];
            if(edit.AnnotationTarget>=0)continue;
            if(annotationUpdates.TryGetValue(index,out var revision))edit=revision;
            if(edit.Tool is ScreenshotTool.CanvasBounds or ScreenshotTool.PastedImage)
            {
                FlushAnnotations();
                var visual=new DrawingVisual();
                var area=edit.Area;
                using(var dc=visual.RenderOpen())
                {
                    var canvasChange=edit.ResultingCanvas;
                    if(canvasChange is {} bounds)
                    {
                        var source=new Rect(-bounds.X*scale,-bounds.Y*scale,w,h);
                        w=ScaleSize(bounds.Width);h=ScaleSize(bounds.Height);
                        var canvas=new RectangleGeometry(new Rect(0,0,w,h));
                        var extra=new CombinedGeometry(GeometryCombineMode.Exclude,canvas,new RectangleGeometry(source));
                        dc.DrawGeometry(Brushes.White,null,extra);
                        dc.DrawImage(current,source);
                    }
                    else dc.DrawImage(current,new Rect(0,0,w,h));
                    if(edit.Image is {} image)
                    {
                        var origin=canvasChange?.TopLeft??new Point();
                        var visible=VisiblePastedBounds(image,area,edit.ImageCrop);
                        dc.DrawImage(PastedPixels(image,edit.ImageCrop),
                            new Rect((visible.X-origin.X)*scale,(visible.Y-origin.Y)*scale,visible.Width*scale,visible.Height*scale));
                    }
                }
                var raster=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);raster.Render(visual);raster.Freeze();current=raster;
            }
            else if(edit.Tool is ScreenshotTool.Black or ScreenshotTool.Pixelate or ScreenshotTool.Blur or ScreenshotTool.Focus){FlushAnnotations();current=ScreenshotRaster.Apply(current,edit,scale,token);}
            else annotations.Add(edit);
        }
        FlushAnnotations();
        token.ThrowIfCancellationRequested();
        var r=new Int32Rect(Math.Clamp((int)Math.Floor(region.X*scale),0,w-1),Math.Clamp((int)Math.Floor(region.Y*scale),0,h-1),0,0);
        r.Width=Math.Min(w-r.X,Math.Max(1,(int)Math.Ceiling(region.Right*scale)-r.X));r.Height=Math.Min(h-r.Y,Math.Max(1,(int)Math.Ceiling(region.Bottom*scale)-r.Y));
        if(r.X==0&&r.Y==0&&r.Width==w&&r.Height==h)return current;
        var cropped=new CroppedBitmap(current,r);cropped.Freeze();return cropped;
    }
    internal static Rect VisiblePastedBounds(BitmapSource image,Rect placement,Int32Rect? crop)
    {
        if(crop is not {} pixels)return placement;
        double X(int column)=>placement.X+placement.Width*column/image.PixelWidth;
        double Y(int row)=>placement.Y+placement.Height*row/image.PixelHeight;
        return new Rect(new Point(X(pixels.X),Y(pixels.Y)),
            new Point(X(pixels.X+pixels.Width),Y(pixels.Y+pixels.Height)));
    }
    internal static Rect PastedCanvasBounds(Rect canvas,Rect visible)=>Rect.Union(canvas,
        new Rect(new Point(Math.Floor(visible.Left),Math.Floor(visible.Top)),new Point(Math.Ceiling(visible.Right),Math.Ceiling(visible.Bottom))));
    internal static BitmapSource PastedPixels(BitmapSource image,Int32Rect? crop)=>
        crop is {} pixels?new CroppedBitmap(image,pixels):image;
    private static BitmapSource Rasterize(BitmapSource source,int w,int h)
    {
        var visual=new DrawingVisual();using(var dc=visual.RenderOpen())dc.DrawImage(source,new Rect(0,0,w,h));
        var bitmap=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);bitmap.Render(visual);bitmap.Freeze();return bitmap;
    }
    internal static void DrawAnnotation(DrawingContext dc,ScreenshotEdit edit)
    {
        if(edit.Text is {} text){if(!string.IsNullOrWhiteSpace(text.Value))dc.DrawText(FormatText(text),text.Position);return;}
        if(edit.Step is {} step){DrawStep(dc,step);return;}
        var brush=new SolidColorBrush(edit.Color);var pen=new Pen(brush,edit.Thickness){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round};
        if(edit.Tool is ScreenshotTool.Line or ScreenshotTool.Frame&&edit.Stroke!=ScreenshotStroke.Solid)
        {
            DrawPatternedAnnotation(dc,edit,brush);
            return;
        }
        if(edit.Tool==ScreenshotTool.Frame){dc.DrawRectangle(null,pen,edit.Area);return;}
        if(edit.Tool is ScreenshotTool.Marker or ScreenshotTool.Pencil)
        {
            // A single stroked geometry avoids dark joints within one marker stroke.
            if(edit.Tool==ScreenshotTool.Pencil&&edit.Start==edit.End&&edit.Points is not {Length:>2})
            {
                dc.DrawEllipse(brush,null,edit.Start,edit.Thickness/2,edit.Thickness/2);return;
            }
            var geometry=CreateFreehandGeometry(edit);
            if(edit.Tool==ScreenshotTool.Marker)dc.PushOpacity(.32);
            dc.DrawGeometry(null,pen,geometry);
            if(edit.Tool==ScreenshotTool.Marker)dc.Pop();
            return;
        }
        if(edit.Tool!=ScreenshotTool.Arrow){dc.DrawLine(pen,edit.Start,edit.End);return;}
        DrawArrow(dc,edit,brush,pen);
    }
    private static void DrawPatternedAnnotation(DrawingContext dc,ScreenshotEdit edit,Brush brush)
    {
        double thickness=edit.Thickness;
        var pen=new Pen(brush,thickness){LineJoin=PenLineJoin.Miter};
        bool dotted=edit.Stroke==ScreenshotStroke.Dotted;

        void DrawEdge(Point start,Point end,bool hasCorners)
        {
            Vector direction=end-start;
            double length=direction.Length;
            if(length<=0)return;
            direction/=length;
            double mark=dotted?thickness:3*thickness;
            double spacing=2*thickness;
            if(hasCorners)
            {
                // Compress the gaps equally at both ends of each side.
                int count=(int)Math.Floor((length-spacing)/(mark+spacing));
                if(count<=0)return;
                double gap=(length-count*mark)/(count+1);
                for(int index=0;index<count;index++)DrawMark(start,direction,gap+index*(mark+gap),mark);
                return;
            }
            int marks=Math.Max(1,(int)Math.Floor((length+spacing)/(mark+spacing)));
            if(marks==1)
            {
                double width=Math.Min(mark,length);
                DrawMark(start,direction,(length-width)/2,width);
                return;
            }
            double step=(length-mark)/(marks-1);
            for(int index=0;index<marks;index++)DrawMark(start,direction,index*step,mark);
        }

        void DrawMark(Point start,Vector direction,double offset,double length)
        {
            if(dotted)
            {
                double radius=Math.Min(thickness,length)/2;
                dc.DrawEllipse(brush,null,start+direction*(offset+length/2),radius,radius);
            }
            else dc.DrawLine(pen,start+direction*offset,start+direction*(offset+length));
        }

        if(edit.Tool==ScreenshotTool.Line)
        {
            DrawEdge(edit.Start,edit.End,false);
            return;
        }
        Rect bounds=edit.Area;
        if(bounds.Width<=0||bounds.Height<=0)return;
        Point[] corners=[bounds.TopLeft,bounds.TopRight,bounds.BottomRight,bounds.BottomLeft];
        double leg=Math.Min((dotted?1:2)*thickness,Math.Min(bounds.Width,bounds.Height)*.3);
        var cornerPaths=new StreamGeometry();
        using(var geometry=cornerPaths.Open())
        {
            for(int index=0;index<corners.Length;index++)
            {
                Point corner=corners[index],next=corners[(index+1)%4],previous=corners[(index+3)%4];
                Vector incoming=previous-corner,outgoing=next-corner;
                incoming.Normalize();
                outgoing.Normalize();
                geometry.BeginFigure(corner+incoming*leg,false,false);
                geometry.PolyLineTo([corner,corner+outgoing*leg],true,false);
                DrawEdge(corner+outgoing*leg,next-outgoing*leg,true);
            }
        }
        dc.DrawGeometry(null,pen,cornerPaths);
    }
    internal static StreamGeometry CreateFreehandGeometry(ScreenshotEdit edit)
    {
        var points=edit.Points is {Length:>=2}?edit.Points:[edit.Start,edit.End];
        Point Smooth(int i)=>i==0||i==points.Length-1?points[i]:new Point((points[i-1].X+2*points[i].X+points[i+1].X)/4,(points[i-1].Y+2*points[i].Y+points[i+1].Y)/4);
        var geometry=new StreamGeometry();
        using(var path=geometry.Open())
        {
            path.BeginFigure(points[0],false,false);
            if(points.Length==2)path.LineTo(points[1],true,false);
            else for(int i=1;i<points.Length-1;i++)
            {
                var control=Smooth(i);var next=Smooth(i+1);
                var end=i==points.Length-2?points[^1]:new Point((control.X+next.X)/2,(control.Y+next.Y)/2);
                // Local low-pass filtering and midpoint curves reduce jitter without timers or cursor lag.
                path.QuadraticBezierTo(control,end,true,false);
            }
        }
        geometry.Freeze();return geometry;
    }
    public static byte[] EncodePng(BitmapSource bitmap,int maximumBytes=ClipboardPayloadValidator.MaximumBytes)
    {
        using var stream=new BoundedImageStream(maximumBytes);try{WritePng(bitmap,stream);}catch(Exception error){if(stream.Exceeded)throw new InvalidDataException("ShotEncodedTooLarge");for(Exception? e=error;e is not null;e=e.InnerException)if(e.Message=="ShotEncodedTooLarge")throw new InvalidDataException("ShotEncodedTooLarge");throw;}return stream.ToArray();
    }

    internal static void SavePng(BitmapSource bitmap,string destination,bool replace,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        destination=Path.GetFullPath(destination);
        string directory=Path.GetDirectoryName(destination)!;
        string temporary=Path.Combine(directory,$".lethen-{Guid.NewGuid():N}.tmp");
        bool created=false;
        try
        {
            using(var stream=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                created=true;
                WritePng(bitmap,stream);
                stream.Flush(flushToDisk:true);
            }
            token.ThrowIfCancellationRequested();
            File.Move(temporary,destination,replace);
            created=false;
        }
        finally
        {
            if(created)File.Delete(temporary);
        }
    }

    private static void WritePng(BitmapSource bitmap,Stream stream)
    {
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        encoder.Save(stream);
    }
    public static OcrPixels ToOcrPixels(BitmapSource source)
    {
        var rgb=new FormatConvertedBitmap(source,PixelFormats.Rgb24,null,0);var bytes=new byte[checked(source.PixelWidth*source.PixelHeight*3)];rgb.CopyPixels(bytes,source.PixelWidth*3,0);var image=new OcrPixels(source.PixelWidth,source.PixelHeight,bytes);
        try{image.Validate();return image;}catch{Array.Clear(bytes);throw;}
    }
    private sealed class BoundedImageStream(int maximumBytes):MemoryStream
    {
        public bool Exceeded {get;private set;}
        private void Guard(long count){if(Position+count>maximumBytes){Exceeded=true;throw new InvalidDataException("ShotEncodedTooLarge");}}
        public override void Write(byte[] buffer,int offset,int count){Guard(count);base.Write(buffer,offset,count);}
        public override void Write(ReadOnlySpan<byte> buffer){Guard(buffer.Length);base.Write(buffer);}
        public override void WriteByte(byte value){Guard(1);base.WriteByte(value);}
        public override void SetLength(long value){if(value>maximumBytes){Exceeded=true;throw new InvalidDataException("ShotEncodedTooLarge");}base.SetLength(value);}
    }
}

internal static class StaRender
{
    internal static Task<T> Run<T>(Func<T> work,CancellationToken token)
    {
        var completion=new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread=new Thread(()=>{try{token.ThrowIfCancellationRequested();completion.TrySetResult(work());}catch(OperationCanceledException){completion.TrySetCanceled(token);}catch(Exception e){completion.TrySetException(e);}}){IsBackground=true,Name="Lethen image rendering"};
        thread.SetApartmentState(ApartmentState.STA);thread.Start();return completion.Task;
    }
}
