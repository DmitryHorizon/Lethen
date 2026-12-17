using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Lethen.App.Services;

/// <summary>Reuses the original vector mark; keeps only the current accent in memory.</summary>
internal static class AccentIcons
{
    private static Color? _color;
    private static Color? _foreground;
    public static BitmapSource? WindowIcon { get; private set; }
    public static BitmapSource? TrayIcon { get; private set; }
    public static bool UpdateAvailable { get; private set; }
    private static BitmapSource? _plainTrayIcon;
    public static void SetUpdateAvailable(bool available)
    {
        if (UpdateAvailable == available) return;
        UpdateAvailable = available;
        RefreshTray();
    }
    private static void RefreshTray()
    {
        if (_plainTrayIcon is null) return;
        if (!UpdateAvailable) { TrayIcon = _plainTrayIcon; return; }
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            drawing.DrawImage(_plainTrayIcon, new Rect(0, 0, 32, 32));
            drawing.DrawEllipse(new SolidColorBrush(Color.FromRgb(16,19,26)), null, new Point(26,26), 6, 6);
            drawing.DrawEllipse(new SolidColorBrush(Color.FromRgb(255,10,61)), null, new Point(26,26), 4, 4);
        }
        var bitmap = new RenderTargetBitmap(32,32,96,96,PixelFormats.Pbgra32);
        bitmap.Render(visual); bitmap.Freeze(); TrayIcon = bitmap;
    }
    public static void Apply(Color accent, Color foreground)
    {
        if (_color == accent && _foreground == foreground) return;
        var mark = (Geometry)Application.Current.FindResource("BrandMark");
        WindowIcon = Render(mark, accent, foreground, 256, false);
        _plainTrayIcon = Render(mark, accent, foreground, 32, true);
        RefreshTray();
        _color = accent; _foreground = foreground;
    }
    private static BitmapSource Render(Geometry mark, Color accent, Color foreground, int size, bool tray)
    {
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            if (!tray) drawing.DrawRoundedRectangle(new SolidColorBrush(accent), null, new Rect(0, 0, size, size), size * .22, size * .22);
            var bounds = mark.Bounds;
            double fill = tray ? .96 : .70;
            double scale = Math.Min(size * fill / bounds.Width, size * fill / bounds.Height);
            drawing.PushTransform(new MatrixTransform(new Matrix(scale, 0, 0, scale, (size - bounds.Width * scale) / 2 - bounds.X * scale, (size - bounds.Height * scale) / 2 - bounds.Y * scale)));
            drawing.DrawGeometry(new SolidColorBrush(tray ? accent : foreground), null, mark);
            drawing.Pop();
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual); bitmap.Freeze(); return bitmap;
    }
}
