using System.Windows;
using System.Windows.Media;

namespace Lethen.App.Services;

internal sealed record ScreenshotArrowCurve(Point From,Point To)
{
    internal static ScreenshotArrowCurve Straight(Point start,Point end)=>
        new(start+(end-start)/3,end-(end-start)/3);
}

internal sealed partial class ScreenshotDocument
{
    private bool ValidArrowControl(Point point)=>point.X>=0&&point.X<=Width&&point.Y>=0&&point.Y<=Height;

    internal static StreamGeometry CreateSegmentGeometry(ScreenshotEdit edit,double endFraction=1)
    {
        var geometry=new StreamGeometry();
        using(var path=geometry.Open())
        {
            path.BeginFigure(edit.Start,false,false);
            if(edit.ArrowCurve is {} curve)
            {
                var first=Interpolate(edit.Start,curve.From,endFraction);
                var middle=Interpolate(curve.From,curve.To,endFraction);
                var last=Interpolate(curve.To,edit.End,endFraction);
                var second=Interpolate(first,middle,endFraction);
                var end=Interpolate(second,Interpolate(middle,last,endFraction),endFraction);
                path.BezierTo(first,second,end,true,false);
            }
            else path.LineTo(Interpolate(edit.Start,edit.End,endFraction),true,false);
        }
        geometry.Freeze();
        return geometry;
    }

    private static Point Interpolate(Point a,Point b,double fraction)=>a+(b-a)*fraction;

    internal static Vector ArrowTipDirection(ScreenshotEdit edit)
    {
        if(edit.ArrowCurve is {} curve)
        {
            var tangent=edit.End-curve.To;
            if(tangent.Length>.001)return tangent;
            tangent=edit.End-curve.From;
            if(tangent.Length>.001)return tangent;
        }
        return edit.End-edit.Start;
    }

    private static void DrawArrow(DrawingContext dc,ScreenshotEdit edit,Brush brush,Pen pen)
    {
        var delta=edit.End-edit.Start;
        double distance=delta.Length;
        if(distance<1)return;
        var direction=ArrowTipDirection(edit);
        direction.Normalize();
        var normal=new Vector(-direction.Y,direction.X);
        double length=Math.Min(distance,Math.Max(12,edit.Thickness*4));
        double trim=length*.55;
        pen.EndLineCap=PenLineCap.Flat;
        if(edit.ArrowCurve is {} curve)
            dc.DrawGeometry(null,pen,CreateSegmentGeometry(edit,ArrowShaftEnd(edit,curve,trim)));
        else if(distance>length)
            dc.DrawLine(pen,edit.Start,edit.End-direction*trim);
        var head=new StreamGeometry();
        using(var path=head.Open())
        {
            path.BeginFigure(edit.End,true,true);
            path.LineTo(edit.End-direction*length+normal*length*.42,true,false);
            path.LineTo(edit.End-direction*length-normal*length*.42,true,false);
        }
        dc.DrawGeometry(brush,null,head);
    }

    private static double ArrowShaftEnd(ScreenshotEdit edit,ScreenshotArrowCurve curve,double trim)
    {
        // Locate the last point before the head along the curve and retain that part of the cubic.
        double near=1,far=0,trimSquared=trim*trim;
        bool Inside(double t)
        {
            double u=1-t;
            var tip=edit.End;
            var offset=(edit.Start-tip)*(u*u*u)+(curve.From-tip)*(3*u*u*t)+(curve.To-tip)*(3*u*t*t);
            return offset.LengthSquared<trimSquared;
        }
        for(int i=1;i<=16;i++)
        {
            far=1-i/16d;
            if(!Inside(far))break;
            near=far;
        }
        for(int i=0;i<10;i++)
        {
            double middle=(near+far)/2;
            if(Inside(middle))near=middle;else far=middle;
        }
        return near;
    }
}
