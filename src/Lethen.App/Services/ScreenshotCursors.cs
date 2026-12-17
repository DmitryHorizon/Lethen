using System.Windows;
using System.Windows.Input;

namespace Lethen.App.Services;

internal static class ScreenshotCursors
{
    private static Cursor? _closedHand;
    internal static Cursor ClosedHand
    {
        get
        {
            if(_closedHand is not null)return _closedHand;
            var resource=Application.GetResourceStream(new Uri("/Lethen;component/Assets/Cursors/grabbing.cur",UriKind.Relative))??throw new InvalidOperationException("Missing panning cursor");
            using var stream=resource.Stream;return _closedHand=new Cursor(stream,true);
        }
    }
}
