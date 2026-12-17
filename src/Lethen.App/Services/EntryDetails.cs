using System.Buffers.Binary;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows.Media.Imaging;
using Lethen.Core;
using Lethen.Windows;

namespace Lethen.App.Services;

public sealed record DetailProperty(string Key,string Value);

/// <summary>Bounded read-only metadata. No Clipboard access, image pixel decode or temporary files.</summary>
public static class EntryDetails
{
    private const int MaximumPaths=100;
    private static readonly HashSet<string> ImageExtensions=new(StringComparer.OrdinalIgnoreCase)
        {".png",".jpg",".jpeg",".bmp",".gif",".tif",".tiff",".webp",".ico"};

    public static Task<IReadOnlyList<DetailProperty>> LoadAsync(HistoryEntry entry,CancellationToken cancellationToken=default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return Task.Run<IReadOnlyList<DetailProperty>>(()=>Load(entry,cancellationToken),cancellationToken);
    }
    public static Task<long?> ReadFileBytesAsync(HistoryEntry entry,CancellationToken token=default)=>Task.Run<long?>(()=>{
        try{
            if(entry.Kind!="Files"||!entry.Formats.TryGetValue("CF_HDROP",out var data)||!ClipboardPayloadValidator.TryFilePaths(data,out var paths)||paths.Length>MaximumPaths)return null;
            long total=0;
            foreach(var path in paths){token.ThrowIfCancellationRequested();if(!IsOrdinaryLocalPath(path,token))return null;total=checked(total+new FileInfo(path).Length);}
            return total;
        }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or OverflowException){return null;}
    },token);

    private static IReadOnlyList<DetailProperty> Load(HistoryEntry entry,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var rows=new List<DetailProperty>{
            new("DetailCreated",entry.LastSeenUtc.ToLocalTime().ToString("G",CultureInfo.CurrentCulture)),
            new("DetailHistoryBytes",Bytes(entry.ByteCount))
        };
        // HistoryEntry exposes defensive copies; take one bounded snapshot on this worker.
        var formats=entry.Formats;
        token.ThrowIfCancellationRequested();
        if(entry.Kind=="Image"){
            foreach(var format in new[]{"PNG","CF_DIBV5","CF_DIB"}){
                if(!formats.TryGetValue(format,out var bytes)||!TryDimensions(format,bytes,out int width,out int height))continue;
                rows.Add(new("DetailDimensions",$"{width} × {height}"));
                rows.Add(new("DetailImageFormat",format=="PNG"?"PNG":"DIB"));
                break;
            }
            // A browser bitmap has no filesystem source path; never invent one from its preview.
            rows.Add(new("DetailFilePath","—"));
        }
        if(entry.Kind=="Files"&&formats.TryGetValue("CF_HDROP",out var drop)&&ClipboardPayloadValidator.TryFilePaths(drop,out var paths)){
            rows.Add(new("DetailFileCount",paths.Length.ToString(CultureInfo.CurrentCulture)));
            foreach(string path in paths.Take(MaximumPaths)){
                token.ThrowIfCancellationRequested();
                rows.Add(new("DetailFileName",Path.GetFileName(path)));
                rows.Add(new("DetailFilePath",path));
                var extension=Path.GetExtension(path);
                if(extension.Length>0)rows.Add(new("DetailFileType",extension.ToUpperInvariant()));
                AddLocalFileMetadata(rows,path,token);
            }
            if(paths.Length>MaximumPaths)rows.Add(new("DetailShownFiles",MaximumPaths.ToString(CultureInfo.CurrentCulture)));
        }
        token.ThrowIfCancellationRequested();
        return new ReadOnlyCollection<DetailProperty>(rows);
    }

    private static void AddLocalFileMetadata(List<DetailProperty> rows,string path,CancellationToken token)
    {
        try{
            if(!IsOrdinaryLocalPath(path,token))return;
            token.ThrowIfCancellationRequested();
            var file=new FileInfo(path);
            if(!file.Exists)return;
            rows.Add(new("DetailFileBytes",Bytes(file.Length)));
            rows.Add(new("DetailFileModified",file.LastWriteTime.ToString("g",CultureInfo.CurrentCulture)));
            if(!ImageExtensions.Contains(file.Extension)||file.Length is <=0 or >64L*1024*1024)return;
            token.ThrowIfCancellationRequested();
            using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            // OnDemand reads the frame header. No pixel buffer is requested or retained.
            var decoder=BitmapDecoder.Create(stream,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnDemand);
            if(decoder.Frames.Count==0)return;
            int width=decoder.Frames[0].PixelWidth,height=decoder.Frames[0].PixelHeight;
            if(DimensionsAllowed(width,height))rows.Add(new("DetailDimensions",$"{width} × {height}"));
        }
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException or System.Security.SecurityException or System.Runtime.InteropServices.COMException){
            // The reference path remains copyable even when the original has moved or is inaccessible.
        }
    }

    private static bool IsOrdinaryLocalPath(string path,CancellationToken token)
    {
        // Never resolve UNC, device paths, mapped network drives, or paths through junctions/symlinks.
        if(path.Length<3||!char.IsAsciiLetter(path[0])||path[1]!=':'||path[2]!='\\')return false;
        string full=Path.GetFullPath(path),root=Path.GetPathRoot(full)!;
        if(new DriveInfo(root).DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.Ram))return false;
        string current=root;
        if((File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)return false;
        foreach(string component in full[root.Length..].Split(Path.DirectorySeparatorChar,StringSplitOptions.RemoveEmptyEntries)){
            token.ThrowIfCancellationRequested();
            current=Path.Combine(current,component);
            if((File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)return false;
        }
        return true;
    }

    private static bool TryDimensions(string format,byte[] bytes,out int width,out int height)
    {
        width=height=0;
        if(format=="PNG"){
            ReadOnlySpan<byte> signature=[137,80,78,71,13,10,26,10];
            if(bytes.Length<33||!bytes.AsSpan(0,8).SequenceEqual(signature)||!bytes.AsSpan(12,4).SequenceEqual("IHDR"u8))return false;
            width=BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16));height=BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20));
        }else{
            if(bytes.Length<40)return false;
            int header=BinaryPrimitives.ReadInt32LittleEndian(bytes);
            if(header is not (40 or 108 or 124)||header>bytes.Length)return false;
            width=BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4));
            int signedHeight=BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(8));
            if(signedHeight==int.MinValue)return false;
            height=Math.Abs(signedHeight);
        }
        return DimensionsAllowed(width,height);
    }
    private static bool DimensionsAllowed(int width,int height)=>width>0&&height>0&&width<=65535&&height<=65535&&(long)width*height<=100_000_000;
    private static string Bytes(long value)=>value.ToString("N0",CultureInfo.CurrentCulture)+" B";
}
