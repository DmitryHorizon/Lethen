using System.Buffers.Binary;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Lethen.Windows;

public static class ScreenshotClipboardPayload
{
    // The PNG is validated before expanding. This DIB exists only in the system Clipboard,
    // never as an additional serialized history format.
    public static byte[] CreateDib(byte[] png)
    {
        if(!ClipboardPayloadValidator.TryImage("PNG",png,out int width,out int height))throw new InvalidDataException("Invalid screenshot");
        using var stream=new MemoryStream(png,false);var decoder=BitmapDecoder.Create(stream,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnLoad);
        var rgb=new FormatConvertedBitmap(decoder.Frames[0],PixelFormats.Bgr24,null,0);int stride=checked((width*3+3)&~3);var result=new byte[checked(40+stride*height)];
        BinaryPrimitives.WriteInt32LittleEndian(result,40);BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(4),width);BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(8),-height);BinaryPrimitives.WriteInt16LittleEndian(result.AsSpan(12),1);BinaryPrimitives.WriteInt16LittleEndian(result.AsSpan(14),24);BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(20),stride*height);
        rgb.CopyPixels(result,stride,40);return result;
    }
}
