using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Lethen.App.Services;

/// <summary>Static, opaque gradient with stochastic rounding instead of visible colour bands.</summary>
internal static class DitheredBackdrop
{
    private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached(
        "State", typeof(State), typeof(DitheredBackdrop));

    public static void Apply(Window window, LinearGradientBrush? source, Border? surface=null)
    {
        var state = (State?)window.GetValue(StateProperty);
        if (source is null) { state?.Disable(); return; }
        if (state is null) { state = new State(window,surface); window.SetValue(StateProperty, state); }
        state.SetSource(source);
    }

    internal static Brush Create(LinearGradientBrush source, int width, int height)
    {
        width = Math.Clamp(width, 1, 4096); height = Math.Clamp(height, 1, 4096);
        var stops = source.GradientStops.OrderBy(s => s.Offset).ToArray();
        // Only rasterise the tinted part. The rest stays a solid fill with no texture.
        bool horizontal = source.StartPoint.Y == source.EndPoint.Y && source.StartPoint.X == 0;
        double end = horizontal ? source.EndPoint.X * stops.First(s => s.Color == stops[^1].Color).Offset : 1;
        int tintedWidth = Math.Clamp((int)Math.Ceiling(width * end), 1, width);
        var pixels = new byte[tintedWidth * height * 4];
        var vector = source.EndPoint - source.StartPoint;
        double length = vector.LengthSquared;
        for (int y = 0; y < height; y++)
        for (int x = 0; x < tintedWidth; x++)
        {
            double position = length == 0 ? 1 : (((x + .5) / width - source.StartPoint.X) * vector.X + ((y + .5) / height - source.StartPoint.Y) * vector.Y) / length;
            int next = 1;
            while (next < stops.Length - 1 && position > stops[next].Offset) next++;
            var a = stops[next - 1]; var b = stops[next];
            double t = b.Offset <= a.Offset ? 1 : Math.Clamp((position - a.Offset) / (b.Offset - a.Offset), 0, 1);
            uint hash = unchecked((uint)x * 0x9e3779b9u ^ (uint)y * 0x85ebca6bu);
            hash ^= hash >> 16; hash *= 0x7feb352du; hash ^= hash >> 15; hash *= 0x846ca68bu; hash ^= hash >> 16;
            double threshold = (hash + .5) / 4294967296d;
            static byte Quantize(double value, double threshold) => (byte)Math.Clamp(Math.Floor(value + threshold), 0, 255);
            int offset = (y * tintedWidth + x) * 4;
            pixels[offset] = Quantize(a.Color.B + (b.Color.B - a.Color.B) * t, threshold);
            pixels[offset + 1] = Quantize(a.Color.G + (b.Color.G - a.Color.G) * t, threshold);
            pixels[offset + 2] = Quantize(a.Color.R + (b.Color.R - a.Color.R) * t, threshold);
            pixels[offset + 3] = 255;
        }
        var image = BitmapSource.Create(tintedWidth, height, 96, 96, PixelFormats.Bgra32, null, pixels, tintedWidth * 4);
        image.Freeze();
        var drawing = new DrawingGroup();
        using (var context = drawing.Open())
        {
            context.DrawRectangle(new SolidColorBrush(stops[^1].Color), null, new Rect(0, 0, 1, 1));
            context.DrawImage(image, new Rect(0, 0, (double)tintedWidth / width, 1));
        }
        drawing.Freeze();
        var result = new DrawingBrush(drawing) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, 1, 1) };
        result.Freeze(); return result;
    }

    private sealed class State
    {
        private readonly Window _window;
        private readonly Border? _surface;
        private readonly DispatcherTimer _resize;
        private LinearGradientBrush? _source;
        private int _width, _height;
        public State(Window window, Border? surface)
        {
            _window = window;
            _surface = surface;
            _resize = new DispatcherTimer(DispatcherPriority.Background, window.Dispatcher) { Interval = TimeSpan.FromMilliseconds(100) };
            _resize.Tick += (_, _) => { _resize.Stop(); Render(); };
            window.SizeChanged += (_, _) => { if (_source is not null) { _resize.Stop(); _resize.Start(); } };
            // Image DPI notifications bubble too; only an actual window DPI change needs a new background.
            window.DpiChanged += (_, args) => { if (ReferenceEquals(args.OriginalSource, window)) { _resize.Stop(); _resize.Start(); } };
            window.Loaded += (_, _) => Render();
            window.Closed += (_, _) => Disable();
        }
        public void Disable() { _resize.Stop(); _source = null; }
        public void SetSource(LinearGradientBrush source)
        {
            if (!ReferenceEquals(source, _source)) { _source = source; _width = 0; }
            Render();
        }
        private void Render()
        {
            if (_source is null) return;
            var dpi = VisualTreeHelper.GetDpi(_window);
            int width = Math.Clamp((int)Math.Ceiling(Math.Max(1, _window.ActualWidth) * dpi.DpiScaleX), 1, 4096);
            int height = Math.Clamp((int)Math.Ceiling(Math.Max(1, _window.ActualHeight) * dpi.DpiScaleY), 1, 4096);
            if (width == _width && height == _height) return;
            _width = width; _height = height;
            var brush=Create(_source,width,height);
            if(_surface is null)_window.Background=brush;
            else _surface.Background=brush;
        }
    }
}
