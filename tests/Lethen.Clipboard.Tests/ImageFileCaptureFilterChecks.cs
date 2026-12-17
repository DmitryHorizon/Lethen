using System.IO;
using System.Text;
using Lethen.Windows;
internal static class ImageFileCaptureFilterChecks
{
 public static int Run()
 {
  int count=0;void Check(bool ok,string name){if(!ok)throw new Exception(name);count++;Console.WriteLine("PASS "+name);}
  byte[] Drop(params string[] paths){var names=Encoding.Unicode.GetBytes(string.Join('\0',paths)+"\0\0");var bytes=new byte[20+names.Length];BitConverter.GetBytes(20u).CopyTo(bytes,0);BitConverter.GetBytes(1u).CopyTo(bytes,16);names.CopyTo(bytes,20);return bytes;}
  Dictionary<string,byte[]> Files(params string[] paths)=>new(){{"CF_HDROP",Drop(paths)}};
  FileAttributes Probe(string path)=>path.EndsWith(".png",StringComparison.OrdinalIgnoreCase)||path.EndsWith(".jpg",StringComparison.OrdinalIgnoreCase)?FileAttributes.Normal:FileAttributes.Directory;
  DriveType Fixed(string _)=>DriveType.Fixed;
  var text=new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes("synthetic ordinary text\0")}};
  Check(ImageFileCaptureFilter.TryFilter(text,out var same,Probe,Fixed)&&ReferenceEquals(same,text),"Plain text captures are unchanged");
  var image=new Dictionary<string,byte[]>{{"PNG",new byte[]{1,2,3}}};
  Check(ImageFileCaptureFilter.TryFilter(image,out same,Probe,Fixed)&&ReferenceEquals(same,image),"Direct image captures remain with the existing image validator");
  foreach(var suffix in new[]{"mp4","mkv","mov","mp3","wav","flac","pdf","docx","zip","exe"})
   Check(!ImageFileCaptureFilter.TryFilter(Files(@"C:\Synthetic\item."+suffix),out _,_=>throw new Exception("Non-image path was probed"),Fixed),"Non-image file excluded: "+suffix);
  Check(!ImageFileCaptureFilter.TryFilter(Files(@"C:\Synthetic\folder.png"),out _,_=>FileAttributes.Directory,Fixed),"Directory with image extension is excluded");
  var mixed=Files(@"C:\Synthetic\one.PNG",@"C:\Synthetic\movie.mp4",@"C:\Synthetic\two.jpg",@"C:\Synthetic\folder.png");
  mixed["UnicodeText"]=Encoding.Unicode.GetBytes("movie path that must not leak\0");mixed["HTML Format"]=[1];mixed["PNG"]=[1];
  Check(ImageFileCaptureFilter.TryFilter(mixed,out var kept,p=>p.EndsWith("folder.png")?FileAttributes.Directory:Probe(p),Fixed)&&kept.Count==1&&ClipboardPayloadValidator.TryFilePaths(kept["CF_HDROP"],out var retained)&&retained.SequenceEqual(new[]{@"C:\Synthetic\one.PNG",@"C:\Synthetic\two.jpg"}),"Mixed selection retains only image paths and strips alternate representations");
  Check(ClipboardPayloadValidator.TryFilePaths(mixed["CF_HDROP"],out var originals)&&originals.Length==4&&mixed.Count==4,"Filtering never mutates caller formats or original drop bytes");
  Check(!ImageFileCaptureFilter.TryFilter(Files(@"\\server\share\image.png"),out _,_=>throw new Exception("UNC was probed"),Fixed),"UNC paths rejected before I/O");
  Check(!ImageFileCaptureFilter.TryFilter(Files(@"\\?\C:\Synthetic\image.png"),out _,_=>throw new Exception("Device path was probed"),Fixed),"Device paths rejected before I/O");
  Check(!ImageFileCaptureFilter.TryFilter(Files(@"Z:\Synthetic\image.png"),out _,_=>throw new Exception("Mapped share was probed"),_=>DriveType.Network),"Mapped network drives rejected before attributes");
  var probed=new List<string>();
  Check(!ImageFileCaptureFilter.TryFilter(Files(@"C:\Junction\child\image.png"),out _,p=>{probed.Add(p);return FileAttributes.Directory|FileAttributes.ReparsePoint;},Fixed)&&probed.SequenceEqual(new[]{@"C:\Junction"}),"Reparse ancestor rejected before entering it");
  Check(!ImageFileCaptureFilter.TryFilter(Files(@"C:\Synthetic\missing.png"),out _,_=>throw new FileNotFoundException(),Fixed),"Missing paths are excluded without capture failure");
  Check(!ImageFileCaptureFilter.TryFilter(Files(@"C:\Synthetic\private.png"),out _,_=>throw new UnauthorizedAccessException(),Fixed),"Inaccessible paths are excluded");
  Check(ImageFileCaptureFilter.TryFilter(Files(@"E:\picture.jpg"),out _,_=>FileAttributes.Normal,_=>DriveType.Removable),"Images on local removable drives are supported");
  var invalid=new Dictionary<string,byte[]>{{"CF_HDROP",[1,2,3]},{"UnicodeText",Encoding.Unicode.GetBytes("rejected list must not become text\0")}};
  Check(!ImageFileCaptureFilter.TryFilter(invalid,out _,Probe,Fixed),"Malformed drop cannot fall back to path text");
  Console.WriteLine($"PASS {count} image-file capture filter checks; synthetic metadata only, no Clipboard or filesystem APIs called.");return 0;
 }
}
