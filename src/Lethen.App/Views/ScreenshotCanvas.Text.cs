using System.Windows;

namespace Lethen.App.Views;

internal sealed partial class ScreenshotCanvas
{
    private Point _lastAnnotationDrag;
    private bool _draggingAnnotation;
    internal event Func<Point,int,bool>? AnnotationPressed;
    internal event Action<Vector>? AnnotationDragged;

    private void MoveAnnotationDrag(Point point)
    {
        var delta=point-_lastAnnotationDrag;
        if(delta.LengthSquared==0)return;
        AnnotationDragged?.Invoke(delta);
        _lastAnnotationDrag=point;
    }
}
