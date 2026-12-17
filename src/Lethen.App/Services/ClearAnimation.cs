using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Lethen.App.ViewModels;
namespace Lethen.App.Services;

/// <summary>A short, memory-only snapshot of visible removed rows. Never delays or drives deletion.</summary>
public static class ClearAnimation
{
 private static readonly DependencyProperty ActiveProperty=DependencyProperty.RegisterAttached("Active",typeof(SwipeAdorner),typeof(ClearAnimation));
 public static bool IsRunning(ListBox list)=>list.GetValue(ActiveProperty) is SwipeAdorner;
 public static bool Show(ListBox list,IReadOnlySet<Guid> removed,bool? animationsEnabled=null)
 {
  if(list.GetValue(ActiveProperty) is SwipeAdorner previous)previous.Finish();
  if(!(animationsEnabled??SystemParameters.ClientAreaAnimation)||!list.IsVisible||removed.Count==0)return false;
  double width=list.ActualWidth,height=list.ActualHeight;
  // Bound transient raster allocation; oversized windows still clear normally.
  if(width<1||height<1||width>2048||height>2048)return false;
  var layer=AdornerLayer.GetAdornerLayer(list);if(layer is null)return false;
  var bounds=new Rect(0,0,width,height);var rows=new List<Rect>();
  foreach(var item in list.Items)
  {
   if(item is not HistoryCard card||!removed.Contains(card.Id)||card.Entry.IsProtected)continue;
   if(list.ItemContainerGenerator.ContainerFromItem(item) is not ListBoxItem {IsVisible:true} container)continue;
   var rect=container.TransformToAncestor(list).TransformBounds(new Rect(container.RenderSize));rect.Intersect(bounds);
   if(!rect.IsEmpty&&rect.Width>0&&rect.Height>0)rows.Add(rect);
  }
  if(rows.Count==0)return false;
  try
  {
   var bitmap=new RenderTargetBitmap((int)Math.Ceiling(width),(int)Math.Ceiling(height),96,96,PixelFormats.Pbgra32);
   bitmap.Render(list);bitmap.Freeze();
   var adorner=new SwipeAdorner(list,layer,bitmap,rows,bounds);
   list.SetValue(ActiveProperty,adorner);layer.Add(adorner);adorner.Start();return true;
  }
  catch(InvalidOperationException){return false;} // A disappearing window must not prevent clearing.
 }
 private sealed class SwipeAdorner:Adorner
 {
  private readonly ListBox _list;private readonly AdornerLayer _layer;private readonly Canvas _canvas=new();private bool _finished;
  public SwipeAdorner(ListBox list,AdornerLayer layer,BitmapSource bitmap,IEnumerable<Rect> rows,Rect bounds):base(list)
  {
   _list=list;_layer=layer;IsHitTestVisible=false;Clip=new RectangleGeometry(bounds);
   foreach(var row in rows)
   {
    var brush=new ImageBrush(bitmap){ViewboxUnits=BrushMappingMode.Absolute,Viewbox=row,Stretch=Stretch.Fill};brush.Freeze();
    var tile=new System.Windows.Shapes.Rectangle{Width=row.Width,Height=row.Height,Fill=brush};
    Canvas.SetLeft(tile,row.Left);Canvas.SetTop(tile,row.Top);_canvas.Children.Add(tile);
   }
   AddVisualChild(_canvas);list.Unloaded+=OnListUnloaded;
  }
  private void OnListUnloaded(object sender,RoutedEventArgs e)=>Finish();
  public void Start()
  {
   var move=new TranslateTransform();_canvas.RenderTransform=move;
   var duration=TimeSpan.FromMilliseconds(160);
   move.BeginAnimation(TranslateTransform.XProperty,new DoubleAnimation(0,42,duration){EasingFunction=new CubicEase{EasingMode=EasingMode.EaseIn}});
   var fade=new DoubleAnimation(1,0,duration);fade.Completed+=(_,_)=>Finish();_canvas.BeginAnimation(OpacityProperty,fade);
  }
  public void Finish()
  {
   if(_finished)return;_finished=true;_list.Unloaded-=OnListUnloaded;_canvas.BeginAnimation(OpacityProperty,null);
   _layer.Remove(this);if(ReferenceEquals(_list.GetValue(ActiveProperty),this))_list.ClearValue(ActiveProperty);
   _canvas.Children.Clear();
  }
  protected override int VisualChildrenCount=>1;
  protected override Visual GetVisualChild(int index)=>index==0?_canvas:throw new ArgumentOutOfRangeException(nameof(index));
  protected override Size MeasureOverride(Size size){_canvas.Measure(AdornedElement.RenderSize);return AdornedElement.RenderSize;}
  protected override Size ArrangeOverride(Size size){_canvas.Arrange(new Rect(size));return size;}
 }
}
