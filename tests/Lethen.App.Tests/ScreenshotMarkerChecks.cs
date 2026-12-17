using System.Windows;
using System.Windows.Media;
using Lethen.App.Services;
using Lethen.App.Views;

internal static partial class Program
{
    private static async Task CheckMarkerSmoothing(Action<bool,string> check)
    {
        var points=Enumerable.Range(0,81).Select(i=>new Point(20+i*2,i==0||i==80?80:80+(i%2==0?-4:4))).ToArray();
        var marker=new ScreenshotEdit(ScreenshotTool.Marker,points[0],points[^1],Colors.Gold,12,Points:points);
        var geometry=ScreenshotDocument.CreateFreehandGeometry(marker);var path=PathGeometry.CreateFromGeometry(geometry);
        var end=path.Figures[0].Segments[^1] switch{PolyQuadraticBezierSegment curve=>curve.Points[^1],QuadraticBezierSegment curve=>curve.Point2,_=>throw new Exception("Expected a smooth quadratic marker path")};
        check(path.Figures[0].StartPoint==points[0]&&(end-points[^1]).Length<.01,"Smoothed marker preserves the exact start and end of the gesture");
        check(geometry.Bounds.Height<2,"Smoothing suppresses synthetic hand jitter from eight pixels to less than two");
        var turn=new Point[]{new(20,20),new(80,20),new(80,80),new(20,80),new(20,20)};
        var curved=ScreenshotDocument.CreateFreehandGeometry(marker with{Points=turn,Start=turn[0],End=turn[^1]});
        check(new Rect(20,20,60,60).Contains(curved.Bounds)&&curved.Bounds.Width>30&&curved.Bounds.Height>30,"Marker preserves broad turns and stays inside the gesture bounds without curve overshoot");
        var viewport=new ScreenshotCanvas();viewport.SetImage(ScreenshotFixture(240,160),240,160);viewport.Measure(new Size(800,500));viewport.Arrange(new Rect(0,0,800,500));viewport.ActualPixels();viewport.Template=marker with{Points=null};
        viewport.BeginStroke(points[0]);foreach(var point in points.Skip(1))viewport.UpdateStroke(point,false);
        check(viewport.Draft?.Points is {Length:>2},"One marker records a freehand stroke without a second tool");
        viewport.UpdateStroke(points[^1],true);var straight=viewport.Draft!;
        check(straight.Points is {Length:2}&&straight.Points[0]==points[0]&&straight.Points[1]==points[^1],"Shift constrains the current marker stroke to an exact straight segment");
        viewport.UpdateStroke(points[^1],false);check(viewport.Draft?.Points is {Length:>2},"Releasing Shift resumes the same freehand marker");
        var finish=new Point(190,83);var completed=viewport.CompleteStroke(finish,false)!;
        check(completed.End==finish&&completed.Points![^1]==finish&&viewport.Draft is null,"Mouse release includes the final cursor point even without a preceding movement event");
        viewport.BeginStroke(new(10,10));for(int i=1;i<9000;i++)viewport.UpdateStroke(new Point(10+i%200,10+i%130),false);
        var longStroke=viewport.CompleteStroke(new Point(230,150),false)!;
        check(longStroke.Points!.Length<=4096&&longStroke.Points[^1]==new Point(230,150),"Long marker gestures keep the existing 4096-point bound and current endpoint");
        var document=new ScreenshotDocument(ScreenshotFixture(240,160));document.Add(completed);
        var before=Pixels(await document.RenderAsync(0,null,CancellationToken.None));document.Undo();var undone=Pixels(await document.RenderAsync(0,null,CancellationToken.None));document.Redo();var after=Pixels(await document.RenderAsync(0,null,CancellationToken.None));
        check(!before.SequenceEqual(undone)&&before.SequenceEqual(after),"Smoothed marker raster survives undo/redo without changing the result");
        var straightDocument=new ScreenshotDocument(ScreenshotFixture(240,160));straightDocument.Add(straight);
        var freeGeometry=ScreenshotDocument.CreateFreehandGeometry(straight);check(freeGeometry.Bounds.Height==0&&freeGeometry.Bounds.Width==160,"Shift marker remains a straight line in exported geometry");
    }
}
