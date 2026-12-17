using System.IO;
using System.Text;
namespace Lethen.Windows;

/// <summary>New-capture policy only. Archive validation/restoration deliberately keeps its existing compatibility.</summary>
public static class ImageFileCaptureFilter
{
 private static readonly HashSet<string> Extensions=new(StringComparer.OrdinalIgnoreCase)
 {".png",".jpg",".jpeg",".bmp",".gif",".tif",".tiff",".webp",".ico"};

 // Called on the capture STA after CloseClipboard, never on the UI thread or under the Clipboard lock.
 // Injected metadata probes allow tests to prove filtering without touching the real Clipboard or filesystem.
 public static bool TryFilter(IReadOnlyDictionary<string,byte[]> formats,out IReadOnlyDictionary<string,byte[]> filtered,
  Func<string,FileAttributes>? getAttributes=null,Func<string,DriveType>? getDriveType=null)
 {
  filtered=formats;
  if(!formats.TryGetValue("CF_HDROP",out var drop))return true;
  if(!ClipboardPayloadValidator.TryFilePaths(drop,out var paths))return false;
  getAttributes??=File.GetAttributes;getDriveType??=root=>new DriveInfo(root).DriveType;
  var attributes=new Dictionary<string,FileAttributes>(StringComparer.OrdinalIgnoreCase);
  var drives=new Dictionary<string,DriveType>(StringComparer.OrdinalIgnoreCase);
  var accepted=new List<string>();
  foreach(var original in paths)
  {
   try
   {
    // Reject UNC, device/extended paths and drive-relative paths before any metadata probe.
    if(original.Length<4||!char.IsAsciiLetter(original[0])||original[1]!=':'||original[2] is not ('\\' or '/'))continue;
    if(!Extensions.Contains(Path.GetExtension(original)))continue;
    string path=Path.GetFullPath(original);string? root=Path.GetPathRoot(path);
    if(root is null||path.AsSpan(root.Length).IndexOf(':')>=0)continue;
    if(!drives.TryGetValue(root,out var drive))drives[root]=drive=getDriveType(root);
    if(drive is not (DriveType.Fixed or DriveType.Removable or DriveType.CDRom or DriveType.Ram))continue;
    var parts=path[root.Length..].Split(new[]{'\\','/'},StringSplitOptions.RemoveEmptyEntries);
    // Bound local metadata work; no enumeration, recursion, file content or image decoding.
    if(parts.Length is 0 or >128)continue;
    string current=root;bool valid=true;
    for(int index=0;index<parts.Length;index++)
    {
     current=Path.Combine(current,parts[index]);
     if(!attributes.TryGetValue(current,out var flags))attributes[current]=flags=getAttributes(current);
     // Check each ancestor before entering it, so a local junction cannot redirect the probe to a network share.
     if((flags&(FileAttributes.ReparsePoint|FileAttributes.Device))!=0||
       (index<parts.Length-1?(flags&FileAttributes.Directory)==0:(flags&FileAttributes.Directory)!=0))
     {valid=false;break;}
    }
    if(valid&&!accepted.Contains(path,StringComparer.OrdinalIgnoreCase))accepted.Add(path);
   }
   catch(Exception error)when(error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
   { /* Missing, inaccessible or unproven paths do not enter new history. */ }
  }
  if(accepted.Count==0)return false;
  var names=Encoding.Unicode.GetBytes(string.Join('\0',accepted)+"\0\0");
  var bytes=new byte[20+names.Length];BitConverter.GetBytes(20u).CopyTo(bytes,0);BitConverter.GetBytes(1u).CopyTo(bytes,16);names.CopyTo(bytes,20);
  // A file-list capture is one coherent kind. Do not retain text/HTML, thumbnails or other representations of rejected originals.
  filtered=new Dictionary<string,byte[]>(StringComparer.Ordinal){{"CF_HDROP",bytes}};
  return true;
 }
}
