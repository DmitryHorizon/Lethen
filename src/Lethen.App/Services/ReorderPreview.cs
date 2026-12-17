using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Lethen.App.Services;

/// <summary>An in-memory preview follows a local reorder drag; never writes a screenshot to disk.</summary>
internal sealed class ReorderPreview : Adorner
{
    private readonly BitmapSource _image;
    private readonly Size _size;
    private Point _position;
    public ReorderPreview(ListBox list,ListBoxItem source):base(list)
    {
        IsHitTestVisible=false;
        double width=Math.Max(1,source.ActualWidth),height=Math.Max(1,source.ActualHeight);
        double scale=Math.Min(1,600/width);
        var drawing=new DrawingVisual();using(var context=drawing.RenderOpen())context.DrawRectangle(new VisualBrush(source),null,new Rect(0,0,width*scale,height*scale));
        var image=new RenderTargetBitmap(Math.Max(1,(int)Math.Ceiling(width*scale)),Math.Max(1,(int)Math.Ceiling(height*scale)),96,96,PixelFormats.Pbgra32);image.Render(drawing);image.Freeze();_image=image;_size=new Size(image.PixelWidth,image.PixelHeight);
    }
    public void MoveTo(Point position){_position=position;InvalidateVisual();}
    protected override void OnRender(DrawingContext drawing)
    {
        var area=AdornedElement.RenderSize;
        double x=Math.Clamp(_position.X+14,0,Math.Max(0,area.Width-_size.Width));
        double y=Math.Clamp(_position.Y+12,0,Math.Max(0,area.Height-_size.Height));
        drawing.PushClip(new RectangleGeometry(new Rect(area)));drawing.PushOpacity(.9);drawing.DrawImage(_image,new Rect(new Point(x,y),_size));drawing.Pop();drawing.Pop();
    }
}

