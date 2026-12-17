using System.Diagnostics;
using System.IO;

namespace Lethen.App.Services;

internal static class ExternalImageEditor
{
    public static bool IsUsable(string path)=>Path.IsPathFullyQualified(path)&&!path.StartsWith(@"\\",StringComparison.Ordinal)&&string.Equals(Path.GetExtension(path),".exe",StringComparison.OrdinalIgnoreCase)&&File.Exists(path);
    public static async Task<bool> OpenAsync(string executable,byte[] png)
    {
        if(!IsUsable(executable)||png.Length is 0 or >128_000_000)return false;
        var directory=Path.Combine(Path.GetTempPath(),"Lethen-Screenshot-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);if((File.GetAttributes(directory)&FileAttributes.ReparsePoint)!=0)throw new IOException("Unsafe export directory");
        string file=Path.Combine(directory,"Screenshot.png");await using(var stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true))await stream.WriteAsync(png);
        // ArgumentList keeps the image path a single argument. Never invoke a shell.
        var start=new ProcessStartInfo(executable){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(executable)!};start.ArgumentList.Add(file);
        using var process=Process.Start(start);return process is not null;
        // External applications may reuse an existing process or modify the file later.
        // Do not delete their working file while they may still need it.
    }
}
