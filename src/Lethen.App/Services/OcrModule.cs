using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;

namespace Lethen.App.Services;

public sealed record OcrPixels(int Width,int Height,byte[] Rgb)
{
    public void Validate(){if(Width<2||Height<2||Width>12000||Height>12000||(long)Width*Height>12_000_000||Rgb.LongLength!=(long)Width*Height*3)throw new InvalidDataException("OcrAreaTooLarge");}
}

/// <summary>Optional pinned Tesseract/Leptonica binaries and Russian + English models. No captures or OCR text on disk.</summary>
public sealed class OcrModule(string portableDirectory)
{
    public const string PackageVersion="5.5.5";
    private const string PackageHash="89EF984A31136B591B0D370788BA8F91A743537AD7C2A8D46B817A8E11D540B2";
    private const string ModelCommit="87416418657359cb625c412a48b6e1d6d41c29bd";
    private static readonly SemaphoreSlim Gate=new(1,1);
    private readonly string _root=Path.GetFullPath(portableDirectory);
    public string DirectoryPath=>Path.Combine(_root,"Modules","OCR","tesseract-5.5.4");
    private string Pending=>Path.Combine(DirectoryPath,"remove-on-restart");
    private static readonly byte[] Sources=Encoding.UTF8.GetBytes("Tesseract 5.5.4 / Leptonica 1.87.0\nWindows x64 native files: https://www.nuget.org/packages/TesseractOCR/5.5.5\nModels: https://github.com/tesseract-ocr/tessdata_fast/tree/"+ModelCommit+"\nEngine and models: Apache-2.0. Leptonica: BSD-2-Clause. See included license texts.\n");
    private static readonly Dictionary<string,(long Length,string Hash)> Files=new(StringComparer.Ordinal)
    {
        ["leptonica-1.87.0.dll"]=(5450752,"0016D1F720962F703F036B5C216F02675E5163D2C055278AD6ADBCFB0CA653EB"),
        ["tesseract55.dll"]=(2878464,"B1ACB4E977884E7C4593FF25A8BF873B644D154E9CE1D3734525E3679A37832C"),
        ["rus.traineddata"]=(3861738,"E16E5E036CCE1D9EC2B00063CF8B54472625B9E14D893A169E2B0DEDEB4DF225"),
        ["eng.traineddata"]=(4113088,"7D4322BD2A7749724879683FC3912CB542F19906C83BCC1A52132556427170B2"),
        ["Leptonica-LICENSE.txt"]=(1521,"87829ABB5BBB00B55A107365DA89E9A33F86C4250169E5A1E5588505BE7D5806"),
        ["Tesseract-LICENSE.txt"]=(11358,"CFC7749B96F63BD31C3C42B5C471BF756814053E847C10F3EB003417BC523D30"),
        ["Models-LICENSE.txt"]=(11358,"CFC7749B96F63BD31C3C42B5C471BF756814053E847C10F3EB003417BC523D30"),
        ["Sources.txt"]=(Sources.Length,Convert.ToHexString(SHA256.HashData(Sources)))
    };
    public bool IsRemovalPending=>File.Exists(Pending);
    public bool HasFiles=>IsRemovalPending||Files.Keys.Any(name=>File.Exists(Path.Combine(DirectoryPath,name)));
    public bool IsInstalled=>!IsRemovalPending&&Files.All(pair=>File.Exists(Path.Combine(DirectoryPath,pair.Key))&&new FileInfo(Path.Combine(DirectoryPath,pair.Key)).Length==pair.Value.Length);

    public async Task InstallAsync(IProgress<double>? progress,CancellationToken token)
    {
        await Gate.WaitAsync(token);
        try
        {
            SafeDirectory(true);if(IsRemovalPending)throw new IOException("OcrRemovalPending");
            if(IsInstalled){await VerifyAsync(token);progress?.Report(1);return;}
            using var client=new HttpClient{Timeout=TimeSpan.FromMinutes(10)};
            bool runtimeReady=true;
            foreach(string name in new[]{"leptonica-1.87.0.dll","tesseract55.dll","Leptonica-LICENSE.txt","Tesseract-LICENSE.txt","Models-LICENSE.txt"})
                if(!await Matches(name,token))runtimeReady=false;
            if(!runtimeReady)
            {
            byte[] package=await Fetch(client,$"https://api.nuget.org/v3-flatcontainer/tesseractocr/{PackageVersion}/tesseractocr.{PackageVersion}.nupkg",PackageHash,20_000_000,token);
            using(var archive=new ZipArchive(new MemoryStream(package),ZipArchiveMode.Read))
            {
                foreach(string name in new[]{"leptonica-1.87.0.dll","tesseract55.dll"})await Save(name,ReadEntry(archive,"runtimes/win-x64/native/"+name),token);
                await Save("Leptonica-LICENSE.txt",ReadEntry(archive,"native-licenses/leptonica.txt"),token);
                var license=ReadEntry(archive,"native-licenses/tesseract.txt");await Save("Tesseract-LICENSE.txt",license,token);await Save("Models-LICENSE.txt",license,token);
            }
            }
            progress?.Report(.5);
            for(int i=0;i<2;i++)
            {
                string name=(i==0?"rus":"eng")+".traineddata";var expected=Files[name];
                if(!await Matches(name,token))await Save(name,await Fetch(client,$"https://raw.githubusercontent.com/tesseract-ocr/tessdata_fast/{ModelCommit}/{name}",expected.Hash,expected.Length,token),token);
                progress?.Report(.7+i*.25);
            }
            await Save("Sources.txt",Sources,token);await VerifyAsync(token);progress?.Report(1);
        }
        finally{Gate.Release();}
    }
    private static byte[] ReadEntry(ZipArchive archive,string path)
    {
        var entry=archive.GetEntry(path)??throw new InvalidDataException("OcrDownloadFailed");
        if(entry.Length<1||entry.Length>6_000_000)throw new InvalidDataException("OcrDownloadFailed");
        using var input=entry.Open();using var output=new MemoryStream();input.CopyTo(output);if(output.Length!=entry.Length)throw new InvalidDataException("OcrDownloadFailed");return output.ToArray();
    }
    private static async Task<byte[]> Fetch(HttpClient client,string url,string hash,long maximum,CancellationToken token)
    {
        using var response=await client.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,token);response.EnsureSuccessStatusCode();
        if(response.RequestMessage?.RequestUri?.Scheme!="https"||response.Content.Headers.ContentLength>maximum)throw new InvalidDataException("OcrDownloadFailed");
        using var input=await response.Content.ReadAsStreamAsync(token);using var output=new MemoryStream();byte[] buffer=new byte[65536];
        int count;while((count=await input.ReadAsync(buffer,token))>0){if(output.Length+count>maximum)throw new InvalidDataException("OcrDownloadFailed");await output.WriteAsync(buffer.AsMemory(0,count),token);}
        byte[] bytes=output.ToArray();if(Convert.ToHexString(SHA256.HashData(bytes))!=hash)throw new InvalidDataException("OcrDownloadFailed");return bytes;
    }
    private async Task Save(string name,byte[] bytes,CancellationToken token)
    {
        var expected=Files[name];if(bytes.LongLength!=expected.Length||Convert.ToHexString(SHA256.HashData(bytes))!=expected.Hash)throw new InvalidDataException("OcrDownloadFailed");
        string path=Path.Combine(DirectoryPath,name);if(File.Exists(path)){if(!await Matches(name,token))throw new IOException("OcrFilesChanged");return;}
        string temporary=path+"."+Guid.NewGuid().ToString("N")+".download";
        try{await File.WriteAllBytesAsync(temporary,bytes,token);token.ThrowIfCancellationRequested();File.Move(temporary,path,false);}
        finally{if(File.Exists(temporary))File.Delete(temporary);}
    }
    private async Task<bool> Matches(string name,CancellationToken token)
    {
        string path=Path.Combine(DirectoryPath,name);if(!File.Exists(path))return false;
        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0||new FileInfo(path).Length!=Files[name].Length)return false;
        using var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,true);
        return Convert.ToHexString(await SHA256.HashDataAsync(input,token))==Files[name].Hash;
    }
    public async Task VerifyAsync(CancellationToken token)
    {
        SafeDirectory(false);if(IsRemovalPending)throw new IOException("OcrRemovalPending");
        foreach(var name in Files.Keys)if(!await Matches(name,token))throw new InvalidDataException("OcrFilesChanged");
    }
    private void SafeDirectory(bool create)
    {
        if(!Directory.Exists(_root))throw new IOException("OcrDownloadFailed");
        string current=_root;
        foreach(string segment in new[]{"","Modules","OCR","tesseract-5.5.4"})
        {
            if(segment.Length>0)current=Path.Combine(current,segment);
            if(create&&!Directory.Exists(current))Directory.CreateDirectory(current);
            if(Directory.Exists(current)&&(File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)throw new IOException("OcrFilesChanged");
        }
    }
    public async Task<string> RecognizeAsync(OcrPixels image,CancellationToken token)
    {
        image.Validate();await Gate.WaitAsync(token);
        try{await VerifyAsync(token);return await Task.Run(()=>TesseractNative.Recognize(DirectoryPath,image,token),token);}
        finally{Gate.Release();}
    }
    public async Task<bool> RemoveAsync(CancellationToken token)
    {
        await Gate.WaitAsync(token);
        try
        {
            SafeDirectory(false);
            if(TesseractNative.IsLoaded(DirectoryPath)){await File.WriteAllTextAsync(Pending,"1\n",token);return false;}
            foreach(string name in Files.Keys){string path=Path.Combine(DirectoryPath,name);if(File.Exists(path)&&(File.GetAttributes(path)&(FileAttributes.ReparsePoint|FileAttributes.Directory))!=0)throw new IOException("OcrFilesChanged");}
            foreach(string name in Files.Keys){string path=Path.Combine(DirectoryPath,name);if(File.Exists(path))File.Delete(path);}
            if(File.Exists(Pending))File.Delete(Pending);return true;
        }
        finally{Gate.Release();}
    }
    public static async Task FinishPendingRemovalAsync(string directory)
    {
        var module=new OcrModule(directory);if(!module.IsRemovalPending)return;
        try{await module.RemoveAsync(CancellationToken.None);}catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or System.Security.SecurityException){}
    }
}
