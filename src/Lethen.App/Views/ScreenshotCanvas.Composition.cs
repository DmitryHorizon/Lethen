using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lethen.App.Services;

namespace Lethen.App.Views;

internal sealed partial class ScreenshotCanvas
{
    private readonly record struct Handle(int X,int Y);
    private readonly record struct GeometryDrag(Handle Handle,Point Start,Rect Bounds);
    private static readonly Handle[] CanvasHandles=[new(-1,-1),new(0,-1),new(1,-1),new(-1,0),new(1,0),new(-1,1),new(0,1),new(1,1)];
    private static readonly Handle[] ImageHandles=[new(-1,-1),new(1,-1),new(-1,1),new(1,1)];
    private GeometryDrag? _compositionDrag;
    private Int32Rect? _cropBeforeEdit;
    private BitmapSource? _croppedPreview;
    internal Rect? CompositionBounds {get;private set;}
    internal BitmapSource? CompositionImage {get;private set;}
    internal Int32Rect? CompositionCrop {get;private set;}
    internal bool EditingCompositionCrop {get;private set;}

    internal void SetComposition(Rect? bounds,BitmapSource? image=null)
    {
        bool fittingOverlay=CompositionImage is not null&&_fit;
        CancelDraft();CompositionBounds=bounds;CompositionImage=image;
        CompositionCrop=_cropBeforeEdit=null;_croppedPreview=null;EditingCompositionCrop=false;
        if(image is not null||fittingOverlay)Fit();
        InvalidateVisual();
    }

    internal void BeginCompositionCrop()
    {
        if(CompositionImage is null||EditingCompositionCrop)return;
        _cropBeforeEdit=CompositionCrop;
        EditingCompositionCrop=true;
        if(_fit)Fit();
        InvalidateVisual();
    }

    internal void EndCompositionCrop(bool apply)
    {
        if(!EditingCompositionCrop)return;
        if(!apply)SetCompositionCrop(_cropBeforeEdit);
        _cropBeforeEdit=null;
        EditingCompositionCrop=false;
        if(_fit)Fit();
        InvalidateVisual();
    }

    private void SetCompositionCrop(Int32Rect? crop)
    {
        if(CompositionCrop==crop)return;
        CompositionCrop=crop;
        _croppedPreview=null;
        InvalidateVisual();
    }

    private Rect CompositionCanvas=>new(0,0,ImageWidth,ImageHeight);

    private Rect VisibleCanvasBounds=>CompositionImage is not null&&CompositionBounds is {} bounds
        ?ScreenshotDocument.PastedCanvasBounds(CompositionCanvas,EditingCompositionCrop?bounds:VisiblePlacement(bounds))
        :CompositionCanvas;

    private Rect VisiblePlacement(Rect bounds)=>CompositionImage is {} image
        ?ScreenshotDocument.VisiblePastedBounds(image,bounds,CompositionCrop):bounds;

    private bool CompositionCornersOnly=>CompositionImage is not null&&!EditingCompositionCrop;

    private Point PositionOf(Rect bounds,Handle handle)=>ImageToView(new(bounds.X+bounds.Width*(handle.X+1)/2,bounds.Y+bounds.Height*(handle.Y+1)/2));
    private Handle? FindHandle(Rect bounds,Point point,bool cornersOnly,double hitRadius=8)
    {
        var handles=cornersOnly?ImageHandles:CanvasHandles;
        var nearest=handles.MinBy(handle=>(PositionOf(bounds,handle)-point).LengthSquared);
        return (PositionOf(bounds,nearest)-point).LengthSquared<=hitRadius*hitRadius?nearest:null;
    }
    private Rect ToView(Rect bounds)=>new(ImageToView(bounds.TopLeft),ImageToView(bounds.BottomRight));

    internal bool BeginCompositionDrag(Point point)
    {
        if(CompositionBounds is not {} bounds)return false;
        var visible=VisiblePlacement(bounds);
        double radius=Math.Min(8,Math.Min(visible.Width,visible.Height)*Zoom/3);
        var handle=FindHandle(visible,point,CompositionCornersOnly,radius);
        if(handle is null&&(!CompositionCornersOnly||!ToView(visible).Contains(point)))return false;
        var dragBounds=EditingCompositionCrop?SourceCropBounds(CompositionImage!):bounds;
        _compositionDrag=new(handle??new Handle(0,0),point,dragBounds);
        return true;
    }

    private void MoveCompositionDrag(Point point)
    {
        if(CompositionBounds is not {} bounds)return;
        var visible=VisiblePlacement(bounds);
        double radius=Math.Min(8,Math.Min(visible.Width,visible.Height)*Zoom/3);
        var handle=_compositionDrag?.Handle??FindHandle(visible,point,CompositionCornersOnly,radius);
        Cursor=HandleCursor(handle,CompositionCornersOnly&&ToView(visible).Contains(point));
        if(_compositionDrag is not {} drag)return;
        var delta=(point-drag.Start)/Zoom;
        if(EditingCompositionCrop&&CompositionImage is {} image)
        {
            ResizeCompositionCrop(drag,delta,bounds,image);
            return;
        }
        var proposed=CompositionImage is null?ResizeBounds(drag.Bounds,drag.Handle.X,drag.Handle.Y,delta):TransformOverlay(drag,delta);
        if(!ScreenshotDocument.ValidCanvasBounds(proposed)||
            (CompositionImage is not null&&!ScreenshotDocument.ValidCanvasBounds(ScreenshotDocument.PastedCanvasBounds(CompositionCanvas,VisiblePlacement(proposed)))))return;
        CompositionBounds=proposed;InvalidateVisual();
    }

    internal void EndCompositionDrag(Point point)
    {
        MoveCompositionDrag(point);
        _compositionDrag=null;
        if(_fit&&CompositionImage is not null)Fit();
    }

    private Rect SourceCropBounds(BitmapSource image)=>CompositionCrop is {} crop
        ?new Rect(crop.X,crop.Y,crop.Width,crop.Height):new Rect(0,0,image.PixelWidth,image.PixelHeight);

    private void ResizeCompositionCrop(GeometryDrag drag,Vector delta,Rect placement,BitmapSource image)
    {
        var bounds=drag.Bounds;
        var handle=drag.Handle;
        delta.X*=image.PixelWidth/placement.Width;
        delta.Y*=image.PixelHeight/placement.Height;
        delta.X=handle.X<0?Math.Max(delta.X,-bounds.Left):Math.Min(delta.X,image.PixelWidth-bounds.Right);
        delta.Y=handle.Y<0?Math.Max(delta.Y,-bounds.Top):Math.Min(delta.Y,image.PixelHeight-bounds.Bottom);
        var region=ResizeBounds(bounds,handle.X,handle.Y,delta);
        Int32Rect? crop=region==new Rect(0,0,image.PixelWidth,image.PixelHeight)?null:
            new Int32Rect((int)region.X,(int)region.Y,(int)region.Width,(int)region.Height);
        if(!ScreenshotDocument.ValidCanvasBounds(ScreenshotDocument.PastedCanvasBounds(CompositionCanvas,
            ScreenshotDocument.VisiblePastedBounds(image,placement,crop))))return;
        SetCompositionCrop(crop);
    }

    private static Cursor HandleCursor(Handle? handle,bool canMove)=>handle switch
        {
            { X:0,Y:0 }=>Cursors.SizeAll,
            { X:0 }=>Cursors.SizeNS,
            { Y:0 }=>Cursors.SizeWE,
            { X:var x,Y:var y }=>x==y?Cursors.SizeNWSE:Cursors.SizeNESW,
            _=>canMove?Cursors.SizeAll:Cursors.Arrow
        };

    internal static Rect ResizeBounds(Rect bounds,int horizontal,int vertical,Vector delta)
    {
        double l=bounds.Left,t=bounds.Top,r=bounds.Right,b=bounds.Bottom;
        if(horizontal<0)l=Math.Min(r-2,l+Math.Round(delta.X));
        if(horizontal>0)r=Math.Max(l+2,r+Math.Round(delta.X));
        if(vertical<0)t=Math.Min(b-2,t+Math.Round(delta.Y));
        if(vertical>0)b=Math.Max(t+2,b+Math.Round(delta.Y));
        return new(new Point(l,t),new Point(r,b));
    }

    private Rect TransformOverlay(GeometryDrag drag,Vector delta)
    {
        var bounds=drag.Bounds;var handle=drag.Handle;
        if(handle is {X:0,Y:0})
        {
            bounds.X+=Math.Round(delta.X);
            bounds.Y+=Math.Round(delta.Y);
            return bounds;
        }
        var visible=VisiblePlacement(bounds);
        double dx=delta.X*handle.X/visible.Width,dy=delta.Y*handle.Y/visible.Height;
        double factor=Math.Max(Math.Max(2/bounds.Width,2/bounds.Height),1+(Math.Abs(dx)>=Math.Abs(dy)?dx:dy));
        double width=Math.Round(bounds.Width*factor),height=Math.Round(bounds.Height*factor);
        double x=handle.X<0?visible.Right:visible.Left,y=handle.Y<0?visible.Bottom:visible.Top;
        return new Rect(Math.Round(x+(bounds.X-x)*width/bounds.Width),Math.Round(y+(bounds.Y-y)*height/bounds.Height),width,height);
    }

    private void DrawComposition(DrawingContext dc,Rect bounds)
    {
        var visible=VisiblePlacement(bounds);
        var target=ToView(visible);var original=ToView(CompositionCanvas);
        var canvas=new RectangleGeometry(original);var proposed=new RectangleGeometry(target);
        if(CompositionImage is {} image)
        {
            var expanded=new RectangleGeometry(ToView(ScreenshotDocument.PastedCanvasBounds(CompositionCanvas,visible)));
            dc.DrawGeometry(Brushes.White,null,new CombinedGeometry(GeometryCombineMode.Exclude,expanded,canvas));
            dc.DrawImage(_croppedPreview??=ScreenshotDocument.PastedPixels(image,CompositionCrop),target);
            if(EditingCompositionCrop&&visible!=bounds)
            {
                var guide=new Pen((Brush)FindResource("Muted"),1){DashStyle=DashStyles.Dash};
                dc.DrawRectangle(null,guide,ToView(bounds));
            }
        }
        else
        {
            dc.DrawGeometry(Brushes.White,null,new CombinedGeometry(GeometryCombineMode.Exclude,proposed,canvas));
            dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(130,0,0,0)),null,new CombinedGeometry(GeometryCombineMode.Exclude,canvas,proposed));
        }
        DrawSelectionHandles(dc,visible,CompositionCornersOnly);
    }

    private void DrawSelectionHandles(DrawingContext dc,Rect bounds,bool cornersOnly,bool drawOutline=true)
    {
        var pen=new Pen((Brush)FindResource("Accent"),1);
        var fill=(Brush)FindResource("Surface");
        if(drawOutline)dc.DrawRectangle(null,pen,ToView(bounds));
        foreach(var handle in cornersOnly?ImageHandles:CanvasHandles)
        {
            var point=PositionOf(bounds,handle);
            dc.DrawRectangle(fill,pen,new Rect(point.X-3.5,point.Y-3.5,7,7));
        }
    }
}
