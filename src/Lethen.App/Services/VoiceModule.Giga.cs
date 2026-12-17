using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Lethen.App.Services;

public sealed partial class VoiceModule
{
    private const string GigaRoot = "https://huggingface.co/csukuangfj/sherpa-onnx-nemo-ctc-punct-giga-am-v3-russian-2025-12-16/resolve/4fb5407ff028a69fec516cdf4c10fac9ddea7c16/";
    private const string GigaRuntimeHash = "A0F71BD93596A0BFAB1CCDFC2445CDC406D97F13D6052AD221B790F34FB77F98";
    private static readonly Dictionary<string,string> GigaHashes = new()
    {
        ["model.int8.onnx"]="D5FEA8DF94263C285E54B21E5774B707C707192D3BDBEFFD7B1EB07FB6743B35",
        ["tokens.txt"]="142DE7570B3DE5B3035CE111A89C228E80E6085273731D944093DDF24FA539CD",
        ["onnxruntime.dll"]="7F66F939A881BAF4F46A2216496798EDF4A1429878B646D12674AA62F27D8A25",
        ["sherpa-onnx-c-api.dll"]="4D97FFBFB72AE5C86CD36967B163C4C96680CE82526859F06B00D2798C0B26E8",
        ["licenses/COPYING.APACHE"]="03379001A7B12A2EC997A25554247D985270B353C10D5BAFEE9AC8D6519820B7",
        ["licenses/COPYING.BSD"]="51928DCE36213C5333BA3172E847D735D4C6E9B7FF2722A326C49067155B82EB",
        ["licenses/COPYING.MINPACK"]="C87B7F8EE88F6195E91743820C00354833583AEF091B72E2D4A49C8E28E798A0",
        ["licenses/COPYING.MPL2"]="66A3107D5AD6A058AAB753EAAC2047CCB2ED0E39465DD0FE5844DA3E300D5172",
        ["licenses/COPYING.README"]="DB640FF2BD90C6ABD6A4D3FBB351E0EE4D555417CF840492054D1CBB2EA85644",
        ["licenses/kaldi_decoder-Apache-2.0.txt"]="CFC7749B96F63BD31C3C42B5C471BF756814053E847C10F3EB003417BC523D30",
        ["licenses/kaldi_native_fbank-Apache-2.0.txt"]="CFC7749B96F63BD31C3C42B5C471BF756814053E847C10F3EB003417BC523D30",
        ["licenses/kaldifst-Apache-2.0.txt"]="A682D6EFD1EE5DEE08A8E405C233C2C198EA70AE0718129DAA83AB58CFE31C5D",
        ["licenses/KissFFT-BSD-3-Clause.txt"]="4D6BCAB46F27D6D0C878E8305D4BDCFE040D52BF6656B9771F04C9FB9902C0ED",
        ["licenses/KissFFT-COPYING.txt"]="A2840585F8411BE8E6826A31EF15AE65C950BD74A2437A73B013398A934AD0C6",
        ["licenses/nlohmann-json-MIT.txt"]="46A65CFFD1EA955132D95A8DD921640714A8D6B537D2E4E482D31145AE95B603",
        ["licenses/ONNX-Runtime-MIT.txt"]="C250D6278F0B47A6439FB7592B08B58A55EB9F535AA49A1DB63211C3F982B674",
        ["licenses/ONNX-Runtime-ThirdPartyNotices.txt"]="FB0AF774B4D7CFFC5B9D046F2AAEADE2F37DF2F80ABF8033C95DFFFCC77A8866",
        ["licenses/OpenFst-Apache-2.0.txt"]="4300529197035FD3452350718A0B8CEE984E9412C9932D7F35FCDE849FC97A4B",
        ["licenses/sherpa-onnx-Apache-2.0.txt"]="3DDF9BE5C28FE27DAD143A5DC76EEA25222AD1DD68934A047064E56ED2FA40C5",
        ["licenses/simple-sentencepiece-Apache-2.0.txt"]="C71D239DF91726FC519C6EB72D318EC65820627232B2F796219E87DCF35D0AB4",
        ["runtime.zip"]=GigaRuntimeHash
    };
    private static readonly string[] GigaLicenses = ["GigaAM-MIT.txt","sherpa-onnx-Apache-2.0.txt","ONNX-Runtime-MIT.txt","ONNX-Runtime-ThirdPartyNotices.txt"];
    private static readonly string[] WhisperLicenses = ["Whisper-model-MIT.txt","whisper.cpp-MIT.txt","Whisper.net-MIT.txt"];
    private static string? _loadedGigaDirectory;
    private static nint _gigaNative, _onnxNative;

    private async Task InstallGigaAsync(IProgress<double>? progress, CancellationToken token)
    {
        using var client = new HttpClient { Timeout=TimeSpan.FromMinutes(20) };
        byte[] package;
        string packagePath = Path.Combine(_directory, "runtime.zip");
        EnsureSafeDirectory(packagePath);
        if (File.Exists(packagePath))
        {
            if (new FileInfo(packagePath).Length > 40_000_000) throw new InvalidDataException();
            package = await File.ReadAllBytesAsync(packagePath, token);
            if (Convert.ToHexString(SHA256.HashData(package)) != GigaRuntimeHash) throw new InvalidDataException();
        }
        else package=await DownloadAsync(client,"https://github.com/DmitryHorizon/Lethen/releases/download/voice-runtime-1.13.8-asr1/Lethen-sherpa-onnx-1.13.8-asr1-win-x64.zip",GigaRuntimeHash,40_000_000,new Progress<double>(v=>progress?.Report(v*.1)),token);
        using(var archive=new ZipArchive(new MemoryStream(package),ZipArchiveMode.Read))
        foreach(var name in GigaHashes.Keys.Where(name => name.EndsWith(".dll") || name.StartsWith("licenses/")))
        {
            using var input=(archive.GetEntry(name)??throw new InvalidDataException()).Open();
            using var output=new MemoryStream();await input.CopyToAsync(output,token);
            var data=output.ToArray();
            if(Convert.ToHexString(SHA256.HashData(data))!=GigaHashes[name])throw new InvalidDataException();
            await SaveOrVerifyAsync(Path.Combine(_directory,name),data,token);
        }
        await SaveOrVerifyAsync(Path.Combine(_directory,"runtime.zip"),package,token);
        foreach(var item in new[]{("tokens.txt",4096), ("model.int8.onnx",224893661)})
        {
            await ReusePreviousGigaFileAsync(item.Item1, item.Item2, token);
            await DownloadFileAsync(client,GigaRoot+item.Item1,Path.Combine(_directory,item.Item1),GigaHashes[item.Item1],item.Item2,
                item.Item1=="tokens.txt"?null:new Progress<double>(v=>progress?.Report(.1+v*.9)),token);
        }
        await InstallLicensesAsync(token);progress?.Report(1);
    }

    private async Task ReusePreviousGigaFileAsync(string name, long limit, CancellationToken token)
    {
        string destination = Path.Combine(_directory, name);
        string source = Path.Combine(portableDirectory, "Modules", "Voice", "gigaam-v3-1.13.8", name);
        if (File.Exists(destination) || !File.Exists(source)) return;
        EnsureSafeDirectory(source);
        EnsureSafeDirectory(destination);
        string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".download";
        try
        {
            await using (var input = File.OpenRead(source))
            {
                if (input.Length > limit) return;
                await using var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 65536, true);
                await input.CopyToAsync(output, token);
                output.Position = 0;
                if (Convert.ToHexString(await SHA256.HashDataAsync(output, token)) != GigaHashes[name]) return;
                output.Flush(true);
            }
            token.ThrowIfCancellationRequested();
            EnsureSafeDirectory(destination);
            File.Move(temporary, destination, overwrite: false);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private string TranscribeGiga(ReadOnlyMemory<float> samples,CancellationToken token)
    {
        if(_loadedGigaDirectory is null)
        {
            // Absolute, verified paths only. Keep handles for the process lifetime:
            // P/Invoke caches addresses, so freeing them would make later calls unsafe.
            _onnxNative=NativeLibrary.Load(Path.Combine(_directory,"onnxruntime.dll"));
            _gigaNative=NativeLibrary.Load(Path.Combine(_directory,"sherpa-onnx-c-api.dll"));
            NativeLibrary.SetDllImportResolver(typeof(SherpaOnnx.OfflineRecognizer).Assembly,(name,_,_)=>name is "sherpa-onnx-c-api" or "sherpa-onnx-c-api.dll"?_gigaNative:0);
            _loadedGigaDirectory=_directory;
        }
        if(!string.Equals(_loadedGigaDirectory,_directory,StringComparison.OrdinalIgnoreCase))throw new IOException("VoiceRestartRequired");
        var config=new SherpaOnnx.OfflineRecognizerConfig();
        config.FeatConfig.SampleRate=16000;config.FeatConfig.FeatureDim=64;
        config.ModelConfig.NeMoCtc.Model=ModelPath;config.ModelConfig.Tokens=Path.Combine(_directory,"tokens.txt");
        config.ModelConfig.NumThreads=Math.Clamp(Environment.ProcessorCount/2,1,4);config.ModelConfig.Provider="cpu";config.DecodingMethod="greedy_search";
        using var recognizer=new SherpaOnnx.OfflineRecognizer(config);
        using var stream=recognizer.CreateStream();
        var buffer=samples.ToArray();
        try
        {
            token.ThrowIfCancellationRequested();stream.AcceptWaveform(16000,buffer);recognizer.Decode(stream);
            token.ThrowIfCancellationRequested();return stream.Result.Text.Trim();
        }
        finally {Array.Clear(buffer);}
    }

    private static byte[] LicenseBytes(string name)
    {
        using var input=typeof(VoiceModule).Assembly.GetManifestResourceStream("Lethen.VoiceLicenses."+name)??throw new FileNotFoundException(name);
        using var output=new MemoryStream();input.CopyTo(output);return output.ToArray();
    }
    private async Task InstallLicensesAsync(CancellationToken token)
    {
        foreach(var name in _engine=="gigaam"?GigaLicenses:WhisperLicenses)
            await SaveOrVerifyAsync(Path.Combine(_directory,name),LicenseBytes(name),token);
    }
    private async Task VerifyFilesAsync(Dictionary<string,string> files,CancellationToken token)
    {
        foreach(var pair in files)
        {
            var path=Path.Combine(_directory,pair.Key);EnsureSafeDirectory(path);
            if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException("VoiceModuleReparsePoint");
            await using var file=File.OpenRead(path);
            if(Convert.ToHexString(await SHA256.HashDataAsync(file,token))!=pair.Value)throw new InvalidDataException("VoiceModuleChanged");
        }
    }
    private void EnsureSafeDirectory(string? targetPath = null)
    {
        string root=Path.TrimEndingDirectorySeparator(Path.GetFullPath(portableDirectory));
        for(string? path=Path.GetFullPath(targetPath ?? _directory);path is not null;path=Path.GetDirectoryName(path))
        {
            if((Directory.Exists(path)||File.Exists(path))&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException("VoiceModuleReparsePoint");
            if(string.Equals(path,root,StringComparison.OrdinalIgnoreCase))return;
        }
        throw new IOException("VoiceModuleOutsideRoot");
    }

    private Dictionary<string,string> OwnedFiles()
    {
        var files=_engine=="gigaam"?new Dictionary<string,string>(GigaHashes):new Dictionary<string,string>
        {
            ["ggml-base.bin"]=ModelHash,["runtime.nupkg"]=RuntimeHash,
            ["runtimes/win-x64/ggml-base-whisper.dll"]="E6C362421B6D5A5C1B52341F88D3D72764DE29F05141748CC3FAAD2F6348063F",
            ["runtimes/win-x64/ggml-cpu-whisper.dll"]="480A23AFC6DEEA301C5CDA66CF462FA2F2EB7FF9BCA63B8F4F933A0E8DC5D4DD",
            ["runtimes/win-x64/ggml-whisper.dll"]="2E0AC238C2BC178A5C1F09B3BDE2421904B191BCE1CC1C13DC64309CA3B9CB36",
            ["runtimes/win-x64/whisper.dll"]="07EC2FAC4946005BA7380F2C2E9CCFA3AD23007592D074AA698ED5DF6BFB4938"
        };
        foreach(var name in _engine=="gigaam"?GigaLicenses:WhisperLicenses)files[name]=Convert.ToHexString(SHA256.HashData(LicenseBytes(name)));
        return files;
    }

    /// <returns>True when Windows still holds a file and a restart is required.</returns>
    public async Task<bool> RemoveAsync(CancellationToken token)
    {
        if(!await InstallGate.WaitAsync(0,token))throw new IOException("VoiceModuleBusy");
        try
        {
            EnsureSafeDirectory();
            if(!Directory.Exists(_directory))return false;
            var files=OwnedFiles();
            var existing=files.Where(pair=>File.Exists(Path.Combine(_directory,pair.Key))).ToDictionary();
            // Preflight every owned file before removing any. Unknown user files stay.
            await VerifyFilesAsync(existing,token);
            string marker=Path.Combine(_directory,"remove-on-restart");EnsureSafeDirectory(marker);
            if(!File.Exists(marker))await File.WriteAllTextAsync(marker,"Lethen voice removal v1",token);
            bool pending=false;
            foreach(var pair in existing)
            {
                token.ThrowIfCancellationRequested();
                try{File.Delete(Path.Combine(_directory,pair.Key));}catch(IOException){pending=true;}catch(UnauthorizedAccessException){pending=true;}
            }
            if(!pending)File.Delete(marker);
            return pending;
        }
        finally {InstallGate.Release();}
    }

    public static async Task FinishPendingRemovalsAsync(string portableDirectory)
    {
        foreach(var engine in new[]{"whisper","gigaam"})
        {
            var module=new VoiceModule(portableDirectory,engine);
            if(!module.IsRemovalPending)continue;
            try{await module.RemoveAsync(CancellationToken.None);}catch(Exception e)when(e is IOException or UnauthorizedAccessException){ /* Leave files intact for a later explicit retry. */ }
        }
    }
}
