using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Lethen.App.Services;

/// <summary>Scrolls only during a local reorder drag; a stationary pointer keeps scrolling.</summary>
internal sealed class DragAutoScroll : IDisposable
{
    private readonly ListBox _list;
    private readonly Action<Point> _scrolled;
    private readonly DispatcherTimer _timer=new(){Interval=TimeSpan.FromMilliseconds(20)};
    private readonly Stopwatch _clock=new();
    private ScrollViewer? _viewer;
    private Point _point;
    private double _speed;
    public DragAutoScroll(ListBox list,Action<Point> scrolled)
    {
        _list=list;_scrolled=scrolled;
        _timer.Tick+=Tick;list.Unloaded+=Unloaded;
    }
    public void Update(Point point)
    {
        _point=point;
        _viewer??=Find<ScrollViewer>(_list);
        var viewport=_viewer is null?null:Find<ScrollContentPresenter>(_viewer);
        if(_viewer is null||viewport is null||!_list.IsVisible||_viewer.ScrollableHeight<=0){Stop();return;}
        var local=_list.TranslatePoint(point,viewport);
        if(!new Rect(viewport.RenderSize).Contains(local)){Stop();return;}
        double band=Math.Min(56,viewport.ActualHeight/4);
        double depth=local.Y<band?-(band-local.Y)/band:local.Y>viewport.ActualHeight-band?(local.Y-(viewport.ActualHeight-band))/band:0;
        _speed=depth==0?0:Math.Sign(depth)*(80+520*Math.Abs(depth));
        if(_speed==0||_speed<0&&_viewer.VerticalOffset<=0||_speed>0&&_viewer.VerticalOffset>=_viewer.ScrollableHeight){Stop();return;}
        if(!_timer.IsEnabled){_clock.Restart();_timer.Start();}
    }
    private void Tick(object? sender,EventArgs args)
    {
        if(_viewer is null||!_list.IsVisible){Stop();return;}
        double seconds=Math.Min(.08,_clock.Elapsed.TotalSeconds);_clock.Restart();
        _viewer.ScrollToVerticalOffset(Math.Clamp(_viewer.VerticalOffset+_speed*seconds,0,_viewer.ScrollableHeight));
        _list.UpdateLayout();_scrolled(_point);Update(_point);
    }
    public void Stop(){_timer.Stop();_clock.Reset();_speed=0;}
    private void Unloaded(object sender,RoutedEventArgs args)=>Stop();
    public void Dispose(){Stop();_timer.Tick-=Tick;_list.Unloaded-=Unloaded;}
    private static T? Find<T>(DependencyObject parent) where T:DependencyObject
    {
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
        {var child=VisualTreeHelper.GetChild(parent,i);if(child is T result)return result;if(Find<T>(child) is {} found)return found;}
        return null;
    }
}
