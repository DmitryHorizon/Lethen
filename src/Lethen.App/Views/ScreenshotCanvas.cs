using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lethen.App.Services;

namespace Lethen.App.Views;

internal sealed partial class ScreenshotCanvas:FrameworkElement
{
    private BitmapSource? _image;
    private Point _origin,_start,_lastPan;
    private bool _drawing,_panning,_fit=true;
    private readonly List<Point> _points=[];
    public int ImageWidth {get;private set;}
    public int ImageHeight {get;private set;}
    public double Zoom {get;private set;}=1;
    public double ZoomPercent=>Zoom*VisualTreeHelper.GetDpi(this).DpiScaleX*100;
    private ScreenshotEdit _template=new(ScreenshotTool.None,new(),new(),Colors.Red);
    private Cursor ToolCursor=>_template.Tool==ScreenshotTool.None?Cursors.Arrow:Cursors.Cross;
    public ScreenshotEdit Template
    {
        get=>_template;
        set{_template=value;if(!_panning)Cursor=ToolCursor;}
    }
    public ScreenshotEdit? Draft {get;private set;}
    internal Rect? SelectionOutline {get;set;}
    internal bool HasShapeDraft=>RectangleBounds is not null||_segmentSelection is not null;
    public event Action<ScreenshotEdit>? Committed;
    public event Action<Rect>? OcrSelected;
    public event Action? ViewChanged;
    public ScreenshotCanvas()
    {
        ClipToBounds=true;Focusable=true;Cursor=ToolCursor;MinHeight=100;
        SizeChanged+=(_,_)=>{if(_fit)Fit();else{ClampOrigin();InvalidateVisual();}};
        MouseDown+=Down;MouseMove+=Move;MouseUp+=Up;
        LostMouseCapture+=(_,_)=>{_drawing=_panning=_draggingAnnotation=false;_compositionDrag=_rectangleDrag=null;_segmentDrag=null;Draft=null;Cursor=ToolCursor;InvalidateVisual();};
        MouseWheel+=(_,e)=>{ZoomAt(Math.Pow(1.15,e.Delta/120d),e.GetPosition(this));e.Handled=true;};
    }
    public void SetImage(BitmapSource? image,int width,int height)
    {
        bool first=_image is null;_image=image;ImageWidth=width;ImageHeight=height;if(first||_fit)Fit();InvalidateVisual();
    }
    public Point ToImage(Point point)=>new(Math.Clamp((point.X-_origin.X)/Zoom,0,ImageWidth),Math.Clamp((point.Y-_origin.Y)/Zoom,0,ImageHeight));
    internal Point ImageToView(Point point)=>new(_origin.X+point.X*Zoom,_origin.Y+point.Y*Zoom);
    public void Fit()
    {
        if(ImageWidth==0||ActualWidth<=0||ActualHeight<=0)return;
        var bounds=VisibleCanvasBounds;
        _fit=true;Zoom=Math.Clamp(Math.Min((ActualWidth-32)/bounds.Width,(ActualHeight-32)/bounds.Height),.001,1/VisualTreeHelper.GetDpi(this).DpiScaleX);
        _origin=new((ActualWidth-bounds.Width*Zoom)/2-bounds.X*Zoom,(ActualHeight-bounds.Height*Zoom)/2-bounds.Y*Zoom);InvalidateVisual();ViewChanged?.Invoke();
    }
    public void ActualPixels(){ZoomAt(1/(Zoom*VisualTreeHelper.GetDpi(this).DpiScaleX),new Point(ActualWidth/2,ActualHeight/2));}
    public void ZoomAt(double factor,Point anchor)
    {
        if(_image is null||_drawing||_rectangleDrag is not null||_segmentDrag is not null||_compositionDrag is not null)return;var imagePoint=new Point((anchor.X-_origin.X)/Zoom,(anchor.Y-_origin.Y)/Zoom);Zoom=Math.Clamp(Zoom*factor,.001,8/VisualTreeHelper.GetDpi(this).DpiScaleX);_fit=false;
        _origin=new(anchor.X-imagePoint.X*Zoom,anchor.Y-imagePoint.Y*Zoom);ClampOrigin();InvalidateVisual();ViewChanged?.Invoke();
    }
    internal void BeginPan(Point position){_panning=true;_lastPan=position;Cursor=ScreenshotCursors.ClosedHand;}
    internal void EndPan(){_panning=false;Cursor=ToolCursor;}
    internal void Pan(Vector delta){_fit=false;_origin+=delta;ClampOrigin();InvalidateVisual();}
    public void CancelDraft(){Draft=_segmentSelection=null;RectangleBounds=null;_drawing=_panning=_draggingAnnotation=false;_compositionDrag=_rectangleDrag=null;_segmentDrag=null;if(IsMouseCaptured)ReleaseMouseCapture();Cursor=ToolCursor;InvalidateVisual();}
    private void ClampOrigin()
    {
        var bounds=VisibleCanvasBounds;
        double w=bounds.Width*Zoom,h=bounds.Height*Zoom,x=bounds.X*Zoom,y=bounds.Y*Zoom;
        _origin=new((w<=ActualWidth?(ActualWidth-w)/2:Math.Clamp(_origin.X+x,ActualWidth-w-24,24))-x,
                    (h<=ActualHeight?(ActualHeight-h)/2:Math.Clamp(_origin.Y+y,ActualHeight-h-24,24))-y);
    }
    internal void BeginStroke(Point point)
    {
        if(Template.Tool==ScreenshotTool.None)return;
        _drawing=true;_start=point;_points.Clear();_points.Add(point);Draft=null;
    }
    internal void UpdateStroke(Point point,bool straightMarker)
    {
        if(!_drawing)return;Point[]? points=null;
        if(Template.Tool is ScreenshotTool.Marker or ScreenshotTool.Pencil)
        {
            // Sample in viewport units, with one reserved endpoint inside the existing 4096-point cap.
            if(_points.Count<4095&&(_points[^1]-point).Length>=1/Math.Max(.001,Zoom))_points.Add(point);
            points=straightMarker&&Template.Tool==ScreenshotTool.Marker?[_start,point]:_points[^1]==point?_points.ToArray():_points.Append(point).ToArray();
        }
        Draft=Template with{Start=_start,End=point,Points=points};InvalidateVisual();
    }
    internal ScreenshotEdit? CompleteStroke(Point point,bool straightMarker)
    {
        if(!_drawing)return null;UpdateStroke(point,straightMarker);var edit=Draft;_drawing=false;Draft=null;InvalidateVisual();
        if(edit?.Tool is ScreenshotTool.Arrow or ScreenshotTool.Line)
        {
            if((edit.End-edit.Start).Length>1)SelectSegment(edit);
            return null;
        }
        if(edit?.Tool is not (ScreenshotTool.Black or ScreenshotTool.Pixelate or ScreenshotTool.Blur or ScreenshotTool.Focus or ScreenshotTool.Frame))return edit;
        var bounds=new Rect(new Point(Math.Round(edit.Area.Left),Math.Round(edit.Area.Top)),
            new Point(Math.Round(edit.Area.Right),Math.Round(edit.Area.Bottom)));
        if(bounds.Width>=2&&bounds.Height>=2)SetRectangleBounds(bounds);
        return null;
    }
    private void Down(object sender,MouseButtonEventArgs e)
    {
        if(!IsEnabled||_image is null)return;
        if(e.ChangedButton==MouseButton.Middle&&!_drawing&&_rectangleDrag is null&&_segmentDrag is null){BeginPan(e.GetPosition(this));CaptureMouse();e.Handled=true;return;}
        if(e.ChangedButton!=MouseButton.Left||_panning)return;var position=e.GetPosition(this);
        if(CompositionBounds is not null){if(BeginCompositionDrag(position)){Focus();CaptureMouse();}e.Handled=true;return;}
        if(RectangleBounds is not null){Focus();BeginRectangleDrag(position);if(_rectangleDrag is not null)CaptureMouse();e.Handled=true;return;}
        if(_segmentSelection is not null){Focus();BeginSegmentDrag(position);if(_segmentDrag is not null)CaptureMouse();e.Handled=true;return;}
        if(Template.Tool==ScreenshotTool.None){Focus();e.Handled=true;return;}
        var p=ToImage(position);
        if((ImageToView(p)-position).Length>1)return;
        if(Template.Tool is ScreenshotTool.Text or ScreenshotTool.Step)
        {
            if(AnnotationPressed?.Invoke(p,e.ClickCount)==true){_draggingAnnotation=true;_lastAnnotationDrag=p;Focus();CaptureMouse();}
            e.Handled=true;return;
        }
        Focus();BeginStroke(p);CaptureMouse();e.Handled=true;
    }
    private void Move(object sender,MouseEventArgs e)
    {
        var position=e.GetPosition(this);
        if(_panning){Pan(position-_lastPan);_lastPan=position;e.Handled=true;return;}
        if(CompositionBounds is not null){MoveCompositionDrag(position);e.Handled=true;return;}
        if(RectangleBounds is not null){MoveRectangleDrag(position);e.Handled=true;return;}
        if(_segmentSelection is not null){MoveSegmentDrag(position);e.Handled=true;return;}
        if(_draggingAnnotation){MoveAnnotationDrag(ToImage(position));e.Handled=true;return;}
        if(!_drawing)return;UpdateStroke(ToImage(position),(Keyboard.Modifiers&ModifierKeys.Shift)!=0);e.Handled=true;
    }
    private void Up(object sender,MouseButtonEventArgs e)
    {
        if(_panning&&e.ChangedButton==MouseButton.Middle){EndPan();ReleaseMouseCapture();e.Handled=true;return;}
        if(_rectangleDrag is not null&&e.ChangedButton==MouseButton.Left){EndRectangleDrag(e.GetPosition(this));ReleaseMouseCapture();e.Handled=true;return;}
        if(_segmentDrag is not null&&e.ChangedButton==MouseButton.Left){EndSegmentDrag(e.GetPosition(this));ReleaseMouseCapture();e.Handled=true;return;}
        if(_draggingAnnotation&&e.ChangedButton==MouseButton.Left)
        {
            MoveAnnotationDrag(ToImage(e.GetPosition(this)));_draggingAnnotation=false;ReleaseMouseCapture();e.Handled=true;return;
        }
        if(_compositionDrag is not null&&e.ChangedButton==MouseButton.Left)
        {
            EndCompositionDrag(e.GetPosition(this));ReleaseMouseCapture();
            e.Handled=true;return;
        }
        if(!_drawing||e.ChangedButton!=MouseButton.Left)return;
        var edit=CompleteStroke(ToImage(e.GetPosition(this)),(Keyboard.Modifiers&ModifierKeys.Shift)!=0);ReleaseMouseCapture();
        if(edit is not null&&(edit.Tool==ScreenshotTool.Pencil||(edit.End-edit.Start).Length>1||
            edit.Tool==ScreenshotTool.Marker&&edit.Points?.Any(p=>(p-edit.Start).Length>1)==true))
        {
            if(edit.Tool==ScreenshotTool.Ocr){if(edit.Area.Width>=2&&edit.Area.Height>=2)OcrSelected?.Invoke(edit.Area);}
            else Committed?.Invoke(edit);
        }
        e.Handled=true;
    }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);dc.DrawRectangle((Brush)FindResource("Canvas"),null,new Rect(RenderSize));if(_image is null)return;
        dc.DrawImage(_image,new Rect(_origin.X,_origin.Y,ImageWidth*Zoom,ImageHeight*Zoom));
        if(CompositionBounds is {} bounds){DrawComposition(dc,bounds);return;}
        if(RectanglePreview is {} rectangle)
        {
            bool frame=rectangle.Tool==ScreenshotTool.Frame;
            if(frame)DrawShapeOnImage(dc,rectangle);
            DrawSelectionHandles(dc,rectangle.Area,false,drawOutline:!frame);
            return;
        }
        if(SegmentPreview is {} arrow){DrawSegmentSelection(dc,arrow);return;}
        if(SelectionOutline is {} selected){var rect=new Rect(ImageToView(selected.TopLeft),ImageToView(selected.BottomRight));dc.DrawRectangle(null,new Pen((Brush)FindResource("Accent"),1.5){DashStyle=DashStyles.Dash},rect);}
        if(Draft is not {} edit)return;
        dc.PushTransform(new TranslateTransform(_origin.X,_origin.Y));dc.PushTransform(new ScaleTransform(Zoom,Zoom));
        if(edit.Tool is ScreenshotTool.Arrow or ScreenshotTool.Frame or ScreenshotTool.Line or ScreenshotTool.Marker or ScreenshotTool.Pencil)ScreenshotDocument.DrawAnnotation(dc,edit);
        else{var accent=(Brush)FindResource("Accent");dc.PushOpacity(.15);dc.DrawRectangle(accent,null,edit.Area);dc.Pop();dc.DrawRectangle(null,new Pen(accent,1.5/Zoom){DashStyle=DashStyles.Dash},edit.Area);}
        dc.Pop();dc.Pop();
    }

    private void DrawShapeOnImage(DrawingContext dc,ScreenshotEdit edit)
    {
        dc.PushClip(new RectangleGeometry(ToView(new Rect(0,0,ImageWidth,ImageHeight))));
        dc.PushTransform(new TranslateTransform(_origin.X,_origin.Y));
        dc.PushTransform(new ScaleTransform(Zoom,Zoom));
        ScreenshotDocument.DrawAnnotation(dc,edit);
        dc.Pop();
        dc.Pop();
        dc.Pop();
    }
}
