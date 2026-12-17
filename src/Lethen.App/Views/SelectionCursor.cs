using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using Microsoft.Win32.SafeHandles;

namespace Lethen.App.Views;

internal static class SelectionCursor
{
    // Native monochrome cursor, transparent center. Round mask rows to whole words.
    public static Cursor Create(double scale)
    {
        int Scale(int value) => (int)Math.Round(value * scale, MidpointRounding.AwayFromZero);
        int center = Scale(12), size = ((center * 2 + 16) / 16) * 16;
        int edge = Math.Max(1, Scale(1));
        int half = edge + (Scale(1) - 1) / 2;
        var and = new byte[size * size / 8];
        var xor = new byte[and.Length];
        Array.Fill(and, (byte)255);
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            int dx = Math.Abs(x - center), dy = Math.Abs(y - center);
            int along = Math.Max(dx, dy), across = Math.Min(dx, dy);
            if (along < Scale(2) || along > center || across > half) continue;
            int index = (y * size + x) / 8;
            byte bit = (byte)(128 >> (x % 8));
            and[index] &= (byte)~bit;
            if (across <= half - edge && along >= Scale(2) + edge && along <= center - edge)
                xor[index] |= bit;
        }
        var handle = CreateCursor(0, center, center, size, size, and, xor);
        if (handle.IsInvalid) throw new Win32Exception();
        return CursorInteropHelper.Create(handle);
    }

    private sealed class CursorHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public CursorHandle() : base(true) { }
        protected override bool ReleaseHandle() => DestroyCursor(handle);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern CursorHandle CreateCursor(nint instance, int x, int y, int width, int height, byte[] and, byte[] xor);
    [DllImport("user32.dll")]
    private static extern bool DestroyCursor(nint cursor);
}
