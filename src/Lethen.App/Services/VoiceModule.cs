using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Whisper.net;
using Whisper.net.LibraryLoader;

namespace Lethen.App.Services;

/// <summary>Optional, pinned CPU runtime and multilingual model. No audio files.</summary>
public sealed partial class VoiceModule(string portableDirectory, string engine = "whisper")
{
    public const string Version = "1.9.1";
    private const string RuntimeHash = "B5224F0DAD44D5EB8233E5D83F4333A8A3FCCADC77095F50F361F06D65E0736B";
    private const string ModelHash = "60ED5BC3DD14EEA856493D334349B405782DDCAF0028D4B5DF4088345FBA2EFE";
    private const int ModelLength = 147951465;
    private static readonly string[] Libraries = ["ggml-base-whisper.dll", "ggml-cpu-whisper.dll", "ggml-whisper.dll", "whisper.dll"];
    private static readonly SemaphoreSlim InstallGate = new(1, 1);
    private readonly string _engine = engine is "whisper" or "gigaam" ? engine : throw new ArgumentException("Unknown voice engine.");
    private readonly string _directory = Path.Combine(portableDirectory, "Modules", "Voice", engine == "gigaam" ? "gigaam-v3-1.13.8-asr1" : Version);
    private string NativeDirectory => Path.Combine(_directory, "runtimes", "win-x64");
    public string ModelPath => Path.Combine(_directory, _engine == "gigaam" ? "model.int8.onnx" : "ggml-base.bin");
    public bool IsRemovalPending => File.Exists(Path.Combine(_directory, "remove-on-restart"));
    public bool HasFiles => IsRemovalPending || File.Exists(ModelPath) || File.Exists(Path.Combine(_directory,"runtime.nupkg")) || (_engine=="gigaam" ? GigaHashes.Keys.Any(name=>File.Exists(Path.Combine(_directory,name))) : Libraries.Any(name=>File.Exists(Path.Combine(NativeDirectory,name))));
    public bool IsInstalled => !IsRemovalPending && File.Exists(ModelPath) && (_engine == "gigaam" ? GigaHashes.Keys.All(name => File.Exists(Path.Combine(_directory, name))) : Libraries.All(name => File.Exists(Path.Combine(NativeDirectory, name))) && File.Exists(Path.Combine(_directory, "runtime.nupkg")));

    public async Task InstallAsync(IProgress<double>? progress, CancellationToken token)
    {
        await InstallGate.WaitAsync(token);
        try
        {
            EnsureSafeDirectory();
            if (IsRemovalPending) throw new IOException("VoiceRemovalPending");
            if (_engine == "gigaam") { await InstallGigaAsync(progress, token); return; }
            using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(20) };
            byte[] package = await DownloadAsync(client,
                $"https://api.nuget.org/v3-flatcontainer/whisper.net.runtime/{Version}/whisper.net.runtime.{Version}.nupkg",
                RuntimeHash, 40_000_000, new Progress<double>(value => progress?.Report(value * 0.12)), token);
            using var archive = new ZipArchive(new MemoryStream(package), ZipArchiveMode.Read);
            foreach (string name in Libraries)
            {
                var entry = archive.GetEntry("build/win-x64/" + name) ?? throw new InvalidDataException();
                using var input = entry.Open();
                using var output = new MemoryStream();
                await input.CopyToAsync(output, token);
                await SaveOrVerifyAsync(Path.Combine(NativeDirectory, name), output.ToArray(), token);
            }
            await SaveOrVerifyAsync(Path.Combine(_directory, "runtime.nupkg"), package, token);
            await DownloadFileAsync(client,
                "https://huggingface.co/ggerganov/whisper.cpp/resolve/5359861c739e955e79d9a303bcbc70fb988958b1/ggml-base.bin",
                ModelPath, ModelHash, ModelLength, new Progress<double>(value => progress?.Report(0.12 + value * 0.88)), token);
            await InstallLicensesAsync(token);
            progress?.Report(1);
        }
        finally { InstallGate.Release(); }
    }

    private static async Task<byte[]> DownloadAsync(HttpClient client, string url, string hash, int limit,
        IProgress<double>? progress, CancellationToken token)
    {
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        long? length = response.Content.Headers.ContentLength;
        if (length > limit) throw new InvalidDataException();
        await using var input = await response.Content.ReadAsStreamAsync(token);
        using var output = new MemoryStream();
        byte[] buffer = new byte[65536];
        int count;
        while ((count = await input.ReadAsync(buffer, token)) > 0)
        {
            if (output.Length + count > limit) throw new InvalidDataException();
            output.Write(buffer, 0, count);
            progress?.Report(length > 0 ? output.Length / (double)length : 0);
        }
        byte[] data = output.ToArray();
        if (Convert.ToHexString(SHA256.HashData(data)) != hash) throw new InvalidDataException();
        return data;
    }

    private async Task DownloadFileAsync(HttpClient client,string url,string path,string expectedHash,long limit,IProgress<double>? progress,CancellationToken token)
    {
        EnsureSafeDirectory(path);
        if(File.Exists(path))
        {
            await using var existing=File.OpenRead(path);
            if(existing.Length>limit||Convert.ToHexString(await SHA256.HashDataAsync(existing,token))!=expectedHash)throw new IOException("VoiceModuleFileConflict");
            progress?.Report(1);return;
        }
        using var response=await client.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,token);response.EnsureSuccessStatusCode();
        long? length=response.Content.Headers.ContentLength;if(length>limit)throw new InvalidDataException();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary=path+"."+Guid.NewGuid().ToString("N")+".download";
        try
        {
            await using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true))
            await using(var input=await response.Content.ReadAsStreamAsync(token))
            using(var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                byte[] buffer=new byte[65536];long received=0;int count;
                while((count=await input.ReadAsync(buffer,token))>0)
                {
                    received+=count;if(received>limit)throw new InvalidDataException();
                    hash.AppendData(buffer,0,count);await output.WriteAsync(buffer.AsMemory(0,count),token);
                    progress?.Report(length>0?received/(double)length:0);
                }
                if(Convert.ToHexString(hash.GetHashAndReset())!=expectedHash)throw new InvalidDataException();
                output.Flush(true);
            }
            token.ThrowIfCancellationRequested();EnsureSafeDirectory(path);File.Move(temporary,path,overwrite:false);
        }
        finally{if(File.Exists(temporary))File.Delete(temporary);}
    }

    private async Task SaveOrVerifyAsync(string path, byte[] data, CancellationToken token)
    {
        EnsureSafeDirectory(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path))
        {
            await using var existing = File.OpenRead(path);
            if (!CryptographicOperations.FixedTimeEquals(await SHA256.HashDataAsync(existing, token), SHA256.HashData(data)))
                throw new IOException("VoiceModuleFileConflict");
            return;
        }
        // Commit only complete files. Cancellation is checked before the short disk
        // commit so it cannot strand an incomplete file under its final name.
        token.ThrowIfCancellationRequested();
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".download";
        await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            await file.WriteAsync(data, CancellationToken.None);
            file.Flush(flushToDisk: true);
        }
        File.Move(temporary, path, overwrite: false);
    }

    public async Task ValidateAsync(CancellationToken token)
    {
        EnsureSafeDirectory();
        if (!IsInstalled) throw new FileNotFoundException();
        if (_engine == "gigaam") { await VerifyFilesAsync(GigaHashes, token); return; }
        EnsureSafeDirectory(ModelPath);
        await using var model = File.OpenRead(ModelPath);
        if (model.Length != ModelLength || Convert.ToHexString(await SHA256.HashDataAsync(model, token)) != ModelHash)
            throw new InvalidDataException();
        EnsureSafeDirectory(Path.Combine(_directory,"runtime.nupkg"));
        await using var package = File.OpenRead(Path.Combine(_directory, "runtime.nupkg"));
        if (Convert.ToHexString(await SHA256.HashDataAsync(package, token)) != RuntimeHash)
            throw new InvalidDataException();
        package.Position = 0;
        using var zip = new ZipArchive(package, ZipArchiveMode.Read, leaveOpen: true);
        foreach (string name in Libraries)
        {
            EnsureSafeDirectory(Path.Combine(NativeDirectory,name));
            await using var expected = zip.GetEntry("build/win-x64/" + name)!.Open();
            await using var actual = File.OpenRead(Path.Combine(NativeDirectory, name));
            byte[] expectedHash = await SHA256.HashDataAsync(expected, token);
            byte[] actualHash = await SHA256.HashDataAsync(actual, token);
            if (!CryptographicOperations.FixedTimeEquals(expectedHash, actualHash))
                throw new InvalidDataException();
        }
    }

    public async Task<string> TranscribeAsync(ReadOnlyMemory<float> samples, string language, CancellationToken token)
    {
        await InstallGate.WaitAsync(token);
        try
        {
        token.ThrowIfCancellationRequested();
        if (samples.IsEmpty) return "";
        await ValidateAsync(token);
        if (_engine == "gigaam") return TranscribeGiga(samples, token);
        RuntimeOptions.LibraryPath = Path.Combine(_directory, "whisper.dll");
        RuntimeOptions.RuntimeLibraryOrder = [RuntimeLibrary.Cpu];
        using var factory = WhisperFactory.FromPath(ModelPath, new WhisperFactoryOptions { UseGpu = false });
        using var processor = factory.CreateBuilder().WithLanguage(language).WithNoContext().WithoutStringPool()
            .WithThreads(Math.Clamp(Environment.ProcessorCount / 2, 1, 4)).Build();
        var result = new StringBuilder();
        await foreach (var segment in processor.ProcessAsync(samples, token)) result.Append(segment.Text);
        token.ThrowIfCancellationRequested();
        return result.ToString().Trim();
        }
        finally { InstallGate.Release(); }
    }
}
