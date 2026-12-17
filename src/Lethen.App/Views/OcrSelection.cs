using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Lethen.App.Services;

namespace Lethen.App.Views;

internal sealed class OcrSelection : IDisposable
{
    private readonly List<OcrSelectionOverlay> _windows=[];
    private readonly TaskCompletionSource<ScreenArea?> _completion=new(TaskCreationOptions.RunContinuationsAsynchronously);
    private (int X,int Y)? _start;
    private ScreenArea? _area;
    private FrozenDesktop? _desktop;
    internal BitmapSource Crop(ScreenArea area) => (_desktop ?? throw new ObjectDisposedException(nameof(OcrSelection))).Crop(area);
    public Task<ScreenArea?> SelectAsync(IReadOnlyList<ScreenArea>? monitors=null)
    {
        var screens=monitors??OcrScreen.Monitors();
        // Explicit screen lists are synthetic fixtures and must never access the real desktop.
        if(monitors is null)_desktop=new FrozenDesktop(screens,OcrScreen.CaptureForEditor);
        for(int i=0;i<screens.Count;i++)
        {
            var window=new OcrSelectionOverlay(this,screens[i],_desktop?.Frame(i));
            _windows.Add(window);
            window.Show();
        }
        return _completion.Task;
    }
    internal ScreenArea? Area=>_area;
    internal void Begin(int x,int y){_start=(x,y);_area=null;Refresh();}
    internal void Move(int x,int y){if(_start is {} start){_area=ScreenArea.Between(start.X,start.Y,x,y);Refresh();}}
    internal void Finish(int x,int y)
    {
        Move(x,y);var area=_area;CloseOverlays();_completion.TrySetResult(area is {Width:>=2,Height:>=2}?area:null);
    }
    private void Refresh(){foreach(var window in _windows)window.InvalidateVisual();}
    public void Cancel(){Dispose();_completion.TrySetResult(null);}
    public void Dispose(){CloseOverlays();_desktop?.Dispose();_desktop=null;}
    private void CloseOverlays(){foreach(var window in _windows.ToArray())window.Close();_windows.Clear();}
}

internal sealed class OcrSelectionOverlay:Window
{
    private readonly OcrSelection _owner;
    private readonly ScreenArea _monitor;
    private readonly QuickWindowInput _input;
    private BitmapSource? _frame;
    internal OcrSelectionOverlay(OcrSelection owner,ScreenArea monitor,BitmapSource? frame=null)
    {
        _owner=owner;_monitor=monitor;WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;AllowsTransparency=true;Background=Brushes.Transparent;ShowInTaskbar=false;ShowActivated=false;Topmost=true;_frame=frame;
        Width=monitor.Width;Height=monitor.Height;Focusable=false;
        _input=new QuickWindowInput(this,new TextBox{Visibility=Visibility.Collapsed},false);
        SourceInitialized+=(_,_)=>OcrScreen.Place(new WindowInteropHelper(this).Handle,_monitor);
        Loaded+=(_,_)=>OcrScreen.Place(new WindowInteropHelper(this).Handle,_monitor);
        Loaded+=(_,_)=>UpdateCursor(VisualTreeHelper.GetDpi(this).DpiScaleX);
        DpiChanged+=(_,e)=>UpdateCursor(e.NewDpi.DpiScaleX);
        Closed+=(_,_)=>{_frame=null;Cursor?.Dispose();_input.Dispose();};
        PreviewMouseLeftButtonDown+=(_,e)=>{var point=OcrScreen.Cursor();owner.Begin(point.X,point.Y);CaptureMouse();e.Handled=true;};
        PreviewMouseMove+=(_,e)=>{if(IsMouseCaptured){var point=OcrScreen.Cursor();owner.Move(point.X,point.Y);e.Handled=true;}};
        PreviewMouseLeftButtonUp+=(_,e)=>{if(IsMouseCaptured){var point=OcrScreen.Cursor();ReleaseMouseCapture();owner.Finish(point.X,point.Y);e.Handled=true;}};
        PreviewMouseRightButtonDown+=(_,e)=>{owner.Cancel();e.Handled=true;};
        PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Escape){owner.Cancel();e.Handled=true;}};
    }
    private void UpdateCursor(double scale)
    {
        var prior=Cursor;
        Cursor=SelectionCursor.Create(scale);
        prior?.Dispose();
    }
    protected override void OnRender(DrawingContext context)
    {
        base.OnRender(context);var full=new RectangleGeometry(new Rect(RenderSize));Geometry shade=full;
        if(_frame is not null)context.DrawImage(_frame,new Rect(RenderSize));
        if(_owner.Area is {} area)
        {
            var first=PointFromScreen(new Point(area.Left,area.Top));var last=PointFromScreen(new Point(area.Right,area.Bottom));var rectangle=new Rect(first,last);
            if(rectangle.Width>0&&rectangle.Height>0)
            {
                var selection=new RectangleGeometry(rectangle);shade=Geometry.Combine(full,selection,GeometryCombineMode.Exclude,null);
                context.DrawRectangle(Brushes.Transparent,new Pen((Brush)FindResource("Accent"),1.5),rectangle);
            }
        }
        context.DrawGeometry(new SolidColorBrush(Color.FromArgb(75,0,0,0)),null,shade);
    }
}
