using System.Windows;
using System.Windows.Input;
using Lethen.App.Services;

namespace Lethen.App.Views;

internal sealed partial class ScreenshotCanvas
{
    private GeometryDrag? _rectangleDrag;
    internal Rect? RectangleBounds {get;private set;}
    internal ScreenshotEdit? RectanglePreview=>RectangleBounds is {} bounds
        ?Template with{Start=bounds.TopLeft,End=bounds.BottomRight}:null;
    internal event Action? RectangleSelectionChanged;
    internal event Action? RectangleApplyRequested;
    private Handle? FindRectangleHandle(Rect bounds,Point point)=>
        FindHandle(bounds,point,false,Math.Min(8,Math.Min(bounds.Width,bounds.Height)*Zoom/3));

    private void SetRectangleBounds(Rect bounds)
    {
        if(RectangleBounds==bounds)return;
        RectangleBounds=bounds;
        InvalidateVisual();
        RectangleSelectionChanged?.Invoke();
    }

    internal void BeginRectangleDrag(Point point)
    {
        if(RectangleBounds is not {} bounds)return;
        var handle=FindRectangleHandle(bounds,point);
        if(handle is null&&!ToView(bounds).Contains(point))
        {
            RectangleApplyRequested?.Invoke();
            return;
        }
        _rectangleDrag=new(handle??new Handle(0,0),point,bounds);
    }

    internal void MoveRectangleDrag(Point point)
    {
        if(RectangleBounds is not {} bounds)return;
        Cursor=HandleCursor(_rectangleDrag?.Handle??FindRectangleHandle(bounds,point),ToView(bounds).Contains(point));
        if(_rectangleDrag is not {} drag)return;
        var delta=(point-drag.Start)/Zoom;
        var start=drag.Bounds;
        var handle=drag.Handle;
        if(handle is {X:0,Y:0})
        {
            start.Offset(Math.Clamp(Math.Round(delta.X),-start.Left,ImageWidth-start.Right),
                Math.Clamp(Math.Round(delta.Y),-start.Top,ImageHeight-start.Bottom));
            SetRectangleBounds(start);
            return;
        }
        delta.X=handle.X<0?Math.Max(delta.X,-start.Left):Math.Min(delta.X,ImageWidth-start.Right);
        delta.Y=handle.Y<0?Math.Max(delta.Y,-start.Top):Math.Min(delta.Y,ImageHeight-start.Bottom);
        SetRectangleBounds(ResizeBounds(start,handle.X,handle.Y,delta));
    }

    internal void EndRectangleDrag(Point point)
    {
        MoveRectangleDrag(point);
        _rectangleDrag=null;
    }
}
