using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Lethen.Windows;

/// <summary>Validates only explicitly supported memory formats. Never loads external resources.</summary>
public static class ClipboardPayloadValidator
{
    public const int MaximumBytes = 8 * 1024 * 1024;
    public const long MaximumDecodedBytes = 128_000_000;
    public static readonly IReadOnlySet<string> SupportedFormats = new HashSet<string>(StringComparer.Ordinal)
    { "UnicodeText", "HTML Format", "Rich Text Format", "PNG", "CF_DIB", "CF_DIBV5", "CF_HDROP" };

    public static bool TryValidateAndDescribe(IReadOnlyDictionary<string, byte[]> formats, out string plainText, out string kind)
    {
        plainText=""; kind="Text";
        if(formats.Count==0 || formats.Keys.Any(k=>!SupportedFormats.Contains(k))) return false;
        long total=0;
        foreach(var pair in formats)
        {
            if(pair.Value is null || pair.Value.Length==0 || (total+=pair.Value.Length)>MaximumBytes) return false;
            if(pair.Key is "PNG" or "CF_DIB" or "CF_DIBV5")
            {
                if(!TryImage(pair.Key,pair.Value,out int width,out int height)) return false;
                kind="Image"; plainText=$"{width} × {height}";
            }
            else if(pair.Key=="CF_HDROP")
            {
                if(!TryFilePaths(pair.Value,out var paths)) return false;
                kind="Files"; plainText=string.Join(Environment.NewLine,paths);
            }
        }
        // Text parsing uses the same bounded, conservative parser as Core's independent admission gate.
        foreach(var key in new[]{"Rich Text Format","HTML Format","UnicodeText"})
        {
            if(!formats.TryGetValue(key,out var bytes)) continue;
            if(!Lethen.Core.ClipboardText.TryExtract(key,bytes,out var text)) return false;
            if(key=="UnicodeText" || plainText.Length==0 || kind is "Image" or "Files") plainText=text;
            kind=formats.ContainsKey("HTML Format")||formats.ContainsKey("Rich Text Format")?"RichText":"Text";
        }
        if(kind=="Text" && Uri.TryCreate(plainText.Trim(),UriKind.Absolute,out var uri) && uri.Scheme is "http" or "https") kind="Url";
        return true;
    }

    public static bool TryFilePaths(byte[] bytes,out string[] paths)
    {
        paths=[];
        if(bytes.Length<24 || bytes.Length>MaximumBytes) return false;
        uint offset=BinaryPrimitives.ReadUInt32LittleEndian(bytes);
        if(offset<20 || offset>bytes.Length-4 || (offset&1)!=0 || BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(16))!=1) return false;
        string text;
        try { text=new UnicodeEncoding(false,false,true).GetString(bytes,(int)offset,bytes.Length-(int)offset); }
        catch(DecoderFallbackException){return false;}
        int end=text.IndexOf("\0\0",StringComparison.Ordinal);
        if(end<=0) return false;
        var list=text[..end].Split('\0');
        if(list.Length>1024 || list.Any(p=>p.Length is 0 or >32767 || !Path.IsPathFullyQualified(p))) return false;
        paths=list; return true;
    }

    public static bool TryImage(string format,byte[] bytes,out int width,out int height)=>TryDecodeImage(format,bytes,out width,out height,out _);

    internal const int MaximumPasteBitmapBytes=32*1024*1024;

    internal static BitmapSource? DecodePastedImage(string format,byte[] bytes) =>
        TryDecodeImage(format,bytes,out _,out _,out var image,maximumBytes:format=="PNG"?MaximumBytes:MaximumPasteBitmapBytes)?image:null;

    public static BitmapSource? CreateImagePreview(string format,byte[] bytes,int maximumEdge=320)
    {
        if(!TryDecodeImage(format,bytes,out int width,out int height,out var image,maximumEdge) || image is null)return null;
        double scale=Math.Min(1d,Math.Clamp(maximumEdge,1,1024)/(double)Math.Max(image.PixelWidth,image.PixelHeight));
        if(scale<1){var resized=new TransformedBitmap(image,new ScaleTransform(scale,scale));resized.Freeze();return resized;}
        return image;
    }
    private static bool TryDecodeImage(string format,byte[] bytes,out int width,out int height,out BitmapSource? image,int previewEdge=0,int maximumBytes=MaximumBytes)
    {
        width=height=0;image=null;
        try
        {
            if(bytes.Length>maximumBytes) return false;
            byte[] encoded;
            if(format=="PNG")
            {
                ReadOnlySpan<byte> signature=[137,80,78,71,13,10,26,10];
                if(bytes.Length<33 || !bytes.AsSpan(0,8).SequenceEqual(signature) || !bytes.AsSpan(12,4).SequenceEqual("IHDR"u8)) return false;
                width=BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16));height=BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20));
                if(!DimensionsAllowed(width,height)) return false;
                encoded=bytes;
            }
            else if(format is "CF_DIB" or "CF_DIBV5")
            {
                if(bytes.Length<40) return false;
                int header=BinaryPrimitives.ReadInt32LittleEndian(bytes);
                if(header is not (40 or 108 or 124) || header>bytes.Length) return false;
                width=BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4));
                long signedHeight=BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(8));
                if(signedHeight==int.MinValue) return false;
                height=(int)Math.Abs(signedHeight);
                if(!DimensionsAllowed(width,height) || BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(12))!=1) return false;
                int bits=BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(14));
                uint compression=BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(16));
                if(bits is not (1 or 4 or 8 or 16 or 24 or 32) || compression is not (0 or 3) || compression==3 && bits is not (16 or 32)) return false;
                if(header==124 && (BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(112))!=0 || BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(116))!=0)) return false;
                uint colors=BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(32));
                if(bits<=8 && colors>(1u<<bits) || bits>8 && colors>256) return false;
                long palette=colors!=0?colors:bits<=8?1L<<bits:0;
                long offset=header+(header==40 && compression==3?12:0)+palette*4;
                long stride=(((long)width*bits+31)/32)*4;
                long pixelBytes=stride*height;
                if(offset>bytes.Length || pixelBytes>MaximumDecodedBytes || offset+pixelBytes>bytes.Length) return false;
                encoded=new byte[bytes.Length+14];
                encoded[0]=(byte)'B';encoded[1]=(byte)'M';
                BinaryPrimitives.WriteInt32LittleEndian(encoded.AsSpan(2),encoded.Length);
                BinaryPrimitives.WriteInt32LittleEndian(encoded.AsSpan(10),checked((int)offset+14));
                bytes.CopyTo(encoded,14);
            }
            else return false;
            using var stream=new MemoryStream(encoded,false);
            if(format=="PNG"&&previewEdge>0){
                var preview=new BitmapImage();preview.BeginInit();preview.CacheOption=BitmapCacheOption.OnLoad;preview.CreateOptions=BitmapCreateOptions.IgnoreColorProfile;preview.StreamSource=stream;
                if(width>=height)preview.DecodePixelWidth=Math.Min(width,Math.Clamp(previewEdge,1,1024));else preview.DecodePixelHeight=Math.Min(height,Math.Clamp(previewEdge,1,1024));
                preview.EndInit();preview.Freeze();image=preview;return true;
            }
            var decoder=BitmapDecoder.Create(stream,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnLoad);
            if(decoder.Frames.Count!=1 || decoder.Frames[0].PixelWidth!=width || decoder.Frames[0].PixelHeight!=height) return false;
            decoder.Frames[0].Freeze();
            image=decoder.Frames[0];
            return true;
        }
        catch(Exception ex) when(ex is ArgumentException or IOException or NotSupportedException or InvalidOperationException or OverflowException or System.Runtime.InteropServices.COMException){return false;}
    }
    private static bool DimensionsAllowed(int width,int height)=>width>0 && height>0 && (long)width*height*4<=MaximumDecodedBytes;
}
