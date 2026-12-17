using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Lethen.App.Services;

// Physical coordinates throughout. Keep one frame per screen to avoid allocating
// the empty space between monitors. Never read the desktop again on mouse-up.
internal sealed class FrozenDesktop : IDisposable
{
    private readonly List<(ScreenArea Bounds, BitmapSource Image)> _frames = [];

    public FrozenDesktop(IReadOnlyList<ScreenArea> screens, Func<ScreenArea, BitmapSource> capture)
    {
        if (screens.Sum(s => (long)s.Width * s.Height) > 64_000_000)
            throw new InvalidOperationException("OcrAreaTooLarge");

        foreach (var screen in screens)
        {
            var image = capture(screen);
            if (image.PixelWidth != screen.Width || image.PixelHeight != screen.Height ||
                image.Format != PixelFormats.Bgr32) throw new InvalidOperationException("OcrCaptureFailed");
            image.Freeze();
            _frames.Add((screen, image));
        }
    }

    public BitmapSource Frame(int index) => _frames[index].Image;

    public BitmapSource Crop(ScreenArea area)
    {
        area.Validate(ScreenshotDocument.MaximumPixels);
        ObjectDisposedException.ThrowIf(_frames.Count == 0, this);
        int stride = area.Width * 4;
        var buffer = new byte[checked(stride * area.Height)];
        try
        {
            foreach (var (bounds, image) in _frames)
            {
                int left = Math.Max(area.Left, bounds.Left), top = Math.Max(area.Top, bounds.Top);
                int width = Math.Min(area.Right, bounds.Right) - left;
                int height = Math.Min(area.Bottom, bounds.Bottom) - top;
                if (width <= 0 || height <= 0) continue;
                var source = new Int32Rect(left - bounds.Left, top - bounds.Top, width, height);
                image.CopyPixels(source, buffer, stride, (top - area.Top) * stride + (left - area.Left) * 4);
            }
            var result = BitmapSource.Create(area.Width, area.Height, 96, 96, PixelFormats.Bgr32, null, buffer, stride);
            result.Freeze();
            return result;
        }
        finally { Array.Clear(buffer); }
    }

    public void Dispose() => _frames.Clear();
}
