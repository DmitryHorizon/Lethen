using System.IO;
using System.Windows.Media.Imaging;
using Lethen.Core;
using Lethen.Windows;
namespace Lethen.App.Services;
public static class FileImagePreview
{
    private static readonly HashSet<string> ImageExtensions=new(StringComparer.OrdinalIgnoreCase){".png",".jpg",".jpeg",".bmp",".gif",".tif",".tiff",".webp",".ico"};
    // Metadata-only: gallery filtering must not touch disk, network or image decoders.
    public static bool HasImageReferences(HistoryEntry entry)=>TryImageReferences(entry,out _);
    private static bool TryImageReferences(HistoryEntry entry,out string[] paths)
    {
        paths=[];
        if(entry.Kind!="Files"||!entry.Formats.TryGetValue("CF_HDROP",out var data)||!ClipboardPayloadValidator.TryFilePaths(data,out var originals))return false;
        if(originals.Any(p=>p.StartsWith(@"\\",StringComparison.Ordinal)||!ImageExtensions.Contains(Path.GetExtension(p))))return false;
        paths=originals;return paths.Length>0;
    }
    public static bool TryGetImageFiles(HistoryEntry entry,out string[] paths)
    {
        if(!TryImageReferences(entry,out paths))return false;
        if(paths.Any(p=>!File.Exists(p))){paths=[];return false;}
        return true;
    }
    public static BitmapSource? Load(HistoryEntry entry,int maximumPixels=320)
    {
        if(!TryGetImageFiles(entry,out var paths))return null;
        using var stream=new FileStream(paths[0],FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        if(stream.Length<=0||stream.Length>64L*1024*1024)return null;
        // OnDemand reads metadata before requesting a scaled bitmap; it does not cache a full-size frame.
        var decoder=BitmapDecoder.Create(stream,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnDemand);
        if(decoder.Frames.Count==0)return null;
        var frame=decoder.Frames[0];
        if(frame.PixelWidth<=0||frame.PixelHeight<=0||frame.PixelWidth>65535||frame.PixelHeight>65535||(long)frame.PixelWidth*frame.PixelHeight>100_000_000)return null;
        int width=frame.PixelWidth,height=frame.PixelHeight;
        stream.Position=0;
        var image=new BitmapImage();image.BeginInit();image.StreamSource=stream;image.CacheOption=BitmapCacheOption.OnLoad;
        image.CreateOptions=BitmapCreateOptions.IgnoreColorProfile;
        if(width>=height)image.DecodePixelWidth=Math.Min(width,maximumPixels);else image.DecodePixelHeight=Math.Min(height,maximumPixels);
        image.EndInit();image.Freeze();return image;
    }
}

