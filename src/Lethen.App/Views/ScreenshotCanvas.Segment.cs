using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Lethen.App.Services;

namespace Lethen.App.Views;

internal sealed partial class ScreenshotCanvas
{
    private enum SegmentGrip { Start, End, From, To, Shaft }
    private readonly record struct SegmentDrag(SegmentGrip Grip,Point Origin,ScreenshotEdit Edit);
    private SegmentDrag? _segmentDrag;
    private ScreenshotEdit? _segmentSelection;
    internal ScreenshotEdit? SegmentPreview=>_segmentSelection is {} edit
        ?edit with{Color=Template.Color,Thickness=Template.Thickness,Stroke=Template.Stroke}:null;
    internal event Action? SegmentSelectionStarted;
    internal event Action? SegmentApplyRequested;

    private void SelectSegment(ScreenshotEdit edit)
    {
        _segmentSelection=edit;
        InvalidateVisual();
        SegmentSelectionStarted?.Invoke();
    }

    private SegmentGrip? HitSegment(ScreenshotEdit edit,Point point)
    {
        var grips=SegmentHandles(edit);
        var nearest=grips.MinBy(entry=>(ImageToView(entry.Point)-point).LengthSquared);
        if((ImageToView(nearest.Point)-point).LengthSquared<=64)return nearest.Grip;
        var probe=new Point((point.X-_origin.X)/Zoom,(point.Y-_origin.Y)/Zoom);
        var pen=new Pen(Brushes.Black,edit.Thickness+12/Zoom);
        return ScreenshotDocument.CreateSegmentGeometry(edit).StrokeContains(pen,probe)?SegmentGrip.Shaft:null;
    }

    private static (SegmentGrip Grip,Point Point)[] SegmentHandles(ScreenshotEdit edit)
    {
        if(edit.Tool==ScreenshotTool.Line)return [(SegmentGrip.Start,edit.Start),(SegmentGrip.End,edit.End)];
        var curve=edit.ArrowCurve??ScreenshotArrowCurve.Straight(edit.Start,edit.End);
        return [(SegmentGrip.Start,edit.Start),(SegmentGrip.End,edit.End),(SegmentGrip.From,curve.From),(SegmentGrip.To,curve.To)];
    }

    internal void BeginSegmentDrag(Point point)
    {
        if(SegmentPreview is not {} edit)return;
        if(HitSegment(edit,point) is not {} grip)
        {
            SegmentApplyRequested?.Invoke();
            return;
        }
        _segmentDrag=new(grip,point,edit);
    }

    internal void MoveSegmentDrag(Point point)
    {
        if(SegmentPreview is not {} segment)return;
        if(_segmentDrag is not {} drag)
        {
            Cursor=HitSegment(segment,point) is null?Cursors.Arrow:Cursors.SizeAll;
            return;
        }
        Cursor=Cursors.SizeAll;
        var edit=drag.Edit;
        var delta=(point-drag.Origin)/Zoom;
        var curve=edit.ArrowCurve??ScreenshotArrowCurve.Straight(edit.Start,edit.End);
        Point Clamp(Point p)=>new(Math.Clamp(p.X,0,ImageWidth),Math.Clamp(p.Y,0,ImageHeight));
        switch(drag.Grip)
        {
            case SegmentGrip.Start:
                var start=Clamp(edit.Start+delta);
                if((edit.End-start).LengthSquared<1)return;
                _segmentSelection=edit with{Start=start,ArrowCurve=edit.ArrowCurve is null?null:curve with{From=Clamp(curve.From+(start-edit.Start))}};
                break;
            case SegmentGrip.End:
                var end=Clamp(edit.End+delta);
                if((end-edit.Start).LengthSquared<1)return;
                _segmentSelection=edit with{End=end,ArrowCurve=edit.ArrowCurve is null?null:curve with{To=Clamp(curve.To+(end-edit.End))}};
                break;
            case SegmentGrip.From:
                _segmentSelection=delta.LengthSquared>0?edit with{ArrowCurve=curve with{From=Clamp(curve.From+delta)}}:edit;
                break;
            case SegmentGrip.To:
                _segmentSelection=delta.LengthSquared>0?edit with{ArrowCurve=curve with{To=Clamp(curve.To+delta)}}:edit;
                break;
            case SegmentGrip.Shaft:
                var bounds=edit.Area;
                bounds.Union(curve.From);
                bounds.Union(curve.To);
                delta=new(Math.Clamp(delta.X,-bounds.Left,ImageWidth-bounds.Right),
                    Math.Clamp(delta.Y,-bounds.Top,ImageHeight-bounds.Bottom));
                _segmentSelection=edit with{Start=edit.Start+delta,End=edit.End+delta,
                    ArrowCurve=edit.ArrowCurve is null?null:new(curve.From+delta,curve.To+delta)};
                break;
        }
        InvalidateVisual();
    }

    internal void EndSegmentDrag(Point point)
    {
        MoveSegmentDrag(point);
        _segmentDrag=null;
    }

    private void DrawSegmentSelection(DrawingContext dc,ScreenshotEdit edit)
    {
        DrawShapeOnImage(dc,edit);
        var ink=(Brush)FindResource("Ink");
        var outline=new Pen((Brush)FindResource("Canvas"),1);
        if(edit.ArrowCurve is {} curve)
        {
            var guide=new Pen(ink,1){DashStyle=DashStyles.Dash};
            dc.DrawLine(guide,ImageToView(edit.Start),ImageToView(curve.From));
            dc.DrawLine(guide,ImageToView(edit.End),ImageToView(curve.To));
        }
        var accent=(Brush)FindResource("Accent");
        var controlOutline=new Pen(ink,1);
        foreach(var handle in SegmentHandles(edit))
        {
            bool endpoint=handle.Grip is SegmentGrip.Start or SegmentGrip.End;
            double radius=endpoint?4:3.5;
            dc.DrawEllipse(endpoint?ink:accent,endpoint?outline:controlOutline,ImageToView(handle.Point),radius,radius);
        }
    }
}
