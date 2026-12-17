using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Lethen.App.Services;

/// <summary>Short wheel easing only. Thumb/keyboard/programmatic scrolling remains direct.</summary>
public static class SmoothScrollBehavior
{
    public static readonly DependencyProperty EnabledProperty=DependencyProperty.RegisterAttached(
        "Enabled",typeof(bool),typeof(SmoothScrollBehavior),new PropertyMetadata(false,Changed));
    private static readonly DependencyProperty StateProperty=DependencyProperty.RegisterAttached(
        "State",typeof(State),typeof(SmoothScrollBehavior));
    public static bool GetEnabled(DependencyObject owner)=>(bool)owner.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject owner,bool value)=>owner.SetValue(EnabledProperty,value);
    public static void ScrollToStart(FrameworkElement owner)
    {
        if(owner.GetValue(StateProperty) is State state)state.Reset();
        FindViewer(owner)?.ScrollToVerticalOffset(0);
    }
    private static void Changed(DependencyObject owner,DependencyPropertyChangedEventArgs e)
    {
        if(owner is not FrameworkElement element)return;
        if(element.GetValue(StateProperty) is State old){old.Dispose();element.ClearValue(StateProperty);}
        if((bool)e.NewValue)element.SetValue(StateProperty,new State(element));
    }
    private sealed class State:IDisposable
    {
        private readonly FrameworkElement _owner;
        private bool _running;
        private readonly Stopwatch _clock=new();
        private readonly Queue<double> _issued=new();
        private ScrollViewer? _viewer;
        private double _target;
        private double _position;
        public State(FrameworkElement owner)
        {
            _owner=owner;
            owner.PreviewMouseWheel+=Wheel;
            owner.PreviewMouseLeftButtonDown+=PointerDown;
            owner.PreviewKeyDown+=KeyDown;
            owner.Unloaded+=Unloaded;
        }
        private void Wheel(object sender,MouseWheelEventArgs e)
        {
            if(e.Handled||e.Delta==0)return;
            var viewer=FindViewer(_owner);
            if(viewer is null||viewer.ScrollableHeight<=0)return;
            if(!ReferenceEquals(_viewer,viewer))
            {
                Stop();
                if(_viewer is not null)_viewer.ScrollChanged-=Scrolled;
                _viewer=viewer;viewer.ScrollChanged+=Scrolled;
            }
            int lines=SystemParameters.WheelScrollLines;
            if(lines==0)return;
            double step=lines<0?viewer.ViewportHeight:Math.Max(1,lines)*16d;
            double next=Math.Clamp((_running?_target:viewer.VerticalOffset)-e.Delta/120d*step,0,viewer.ScrollableHeight);
            e.Handled=true;
            if(!SystemParameters.ClientAreaAnimation){Stop();viewer.ScrollToVerticalOffset(next);return;}
            _target=next;
            if(!_running){_position=viewer.VerticalOffset;_running=true;_clock.Restart();CompositionTarget.Rendering+=Tick;}
        }
        private void Tick(object? sender,EventArgs e)
        {
            if(_viewer is null||!_owner.IsVisible){Stop();return;}
            double elapsed=Math.Min(_clock.Elapsed.TotalSeconds,0.05);
            _clock.Restart();
            // Virtualized panels can round each requested offset to a device pixel.
            // Keep the easing position independently so rounding cannot stall it.
            double remaining=_target-_position;
            bool finished=Math.Abs(remaining)<0.5;
            double value=finished?_target:_position+remaining*(1-Math.Exp(-elapsed/0.055));
            value=Math.Clamp(value,0,_viewer.ScrollableHeight);
            _position=value;
            _issued.Enqueue(value);while(_issued.Count>8)_issued.Dequeue();
            _viewer.ScrollToVerticalOffset(value);
            if(finished)Stop();
        }

        private void Scrolled(object sender,ScrollChangedEventArgs e)
        {
            if(!_running||e.VerticalChange==0)return;
            // Cancel on a non-wheel scroll (for example opening Quick View or ScrollIntoView).
            if(_issued.Any(v=>Math.Abs(v-e.VerticalOffset)<1))return;
            Stop();
        }
        private void PointerDown(object sender,MouseButtonEventArgs e)=>Stop();
        private void KeyDown(object sender,KeyEventArgs e)=>Stop();
        private void Unloaded(object sender,RoutedEventArgs e)=>Stop();
        private void Stop()
        {
            if(_running)CompositionTarget.Rendering-=Tick;
            _running=false;_clock.Stop();_issued.Clear();
        }
        public void Reset()=>Stop();
        public void Dispose()
        {
            Stop();
            _owner.PreviewMouseWheel-=Wheel;_owner.PreviewMouseLeftButtonDown-=PointerDown;
            _owner.PreviewKeyDown-=KeyDown;_owner.Unloaded-=Unloaded;
            if(_viewer is not null)_viewer.ScrollChanged-=Scrolled;
        }
    }
    private static ScrollViewer? FindViewer(DependencyObject owner)
    {
        if(owner is ScrollViewer viewer)return viewer;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(owner);i++)
            if(FindViewer(VisualTreeHelper.GetChild(owner,i)) is {} result)return result;
        return null;
    }
}

