using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Lethen.App.Services;

/// <summary>Shows only the destination card's insertion edge without intercepting the drag.</summary>
internal sealed class ReorderIndicator : Adorner
{
    private Rect? _cardBounds;
    private bool _after;
    public ReorderIndicator(ListBox list) : base(list) { IsHitTestVisible = false; }

    public void ShowAt(ListBoxItem row, bool after)
    {
        FrameworkElement card = FindSurface(row) ?? (FrameworkElement)row;
        _cardBounds = new Rect(card.TranslatePoint(new Point(), AdornedElement), card.RenderSize);
        _after = after;
        InvalidateVisual();
    }

    private static Border? FindSurface(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is Border { Name: "RecordSurface" or "ScopeSurface" } surface) return surface;
            if (FindSurface(child) is Border found) return found;
        }
        return null;
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (_cardBounds is not Rect card || card.Width <= 2 || card.Height <= 2) return;
        var brush = (Brush)((FrameworkElement)AdornedElement).FindResource("Accent");
        drawing.PushClip(new RectangleGeometry(new Rect(AdornedElement.RenderSize)));
        // Clip a rounded outline to a narrow strip: the other three edges remain untouched.
        drawing.PushClip(new RectangleGeometry(new Rect(card.Left, _after ? card.Bottom - 7 : card.Top, card.Width, 7)));
        card.Inflate(-1, -1);
        drawing.DrawRoundedRectangle(null, new Pen(brush, 2), card, 18, 18);
        drawing.Pop();
        drawing.Pop();
    }
}