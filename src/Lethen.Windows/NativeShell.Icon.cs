using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Lethen.Windows;

public sealed partial class NativeShell
{
    private BitmapSource? _accentIconSource;
    /// <summary>Replaces only our existing notification icon; failures retain the old icon.</summary>
    public bool TrySetIcon(BitmapSource source)
    {
        VerifyAccess();
        if (_disposed) return false;
        if (ReferenceEquals(source, _accentIconSource)) return true;
        int width = source.PixelWidth, height = source.PixelHeight;
        var pixels = new byte[checked(width * height * 4)];
        var converted = new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
        converted.CopyPixels(pixels, width * 4, 0);
        var header = new IconBitmapHeader { Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32 };
        nint color = CreateDIBSection(0, ref header, 0, out var bits, 0, 0);
        if (color == 0) return false;
        nint mask = 0, replacement = 0;
        try
        {
            Marshal.Copy(pixels, 0, bits, pixels.Length);
            mask = CreateBitmap(width, height, 1, 1, new byte[((width + 15) / 16) * 2 * height]);
            if (mask == 0) return false;
            var info = new RuntimeIconInfo { IsIcon = true, Color = color, Mask = mask };
            replacement = CreateIconIndirect(ref info);
            if (replacement == 0) return false;
            var candidate = _data; candidate.Icon = replacement;
            if (!ShellNotifyIcon(1, ref candidate)) return false;
            nint old = _icon;
            _icon = replacement; _data.Icon = replacement; replacement = 0;
            _accentIconSource = source;
            if (old != 0) DestroyIcon(old);
            return true;
        }
        finally
        {
            if (replacement != 0) DestroyIcon(replacement);
            if (mask != 0) DeleteObject(mask);
            DeleteObject(color);
        }
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct IconBitmapHeader
    {
        public uint Size; public int Width, Height; public ushort Planes, BitCount;
        public uint Compression, SizeImage; public int XPelsPerMeter, YPelsPerMeter; public uint ColorsUsed, ColorsImportant;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct RuntimeIconInfo
    {
        [MarshalAs(UnmanagedType.Bool)] public bool IsIcon;
        public uint XHotspot, YHotspot; public nint Mask, Color;
    }
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, ref IconBitmapHeader header, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll")] private static extern nint CreateBitmap(int width, int height, uint planes, uint bits, byte[] data);
    [DllImport("gdi32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteObject(nint handle);
    [DllImport("user32.dll")] private static extern nint CreateIconIndirect(ref RuntimeIconInfo info);
}
