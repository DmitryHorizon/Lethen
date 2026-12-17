using System.Security.Cryptography;
using System.Text.Json;
using Lethen.Core;

namespace Lethen.Storage;

public sealed record SettingsLoadResult(AppSettings Settings, string? Warning, bool CanSave);
public sealed record SettingsSaveResult(bool Success, string? Error);

/// <summary>
/// Saves preferences beside the executable, never in a fallback user directory.
/// Warning and Error are localization keys; no file contents appear in diagnostics.
/// </summary>
public sealed class PortableSettingsStore
{
    private const int MaximumFileBytes = 64 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly object _gate = new();
    private readonly string _path;
    private bool _loaded;
    private string? _blockedReason;
    private string? _loadedFingerprint;

    public PortableSettingsStore(string baseDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseDirectory);
        _path = Path.Combine(Path.GetFullPath(baseDirectory), "settings.json");
    }

    public SettingsLoadResult Load()
    {
        lock (_gate)
        {
            _loaded = true;
            _blockedReason = null;
            _loadedFingerprint = null;
            try
            {
                var bytes = ReadExisting();
                if (bytes is null) return new(new AppSettings(), null, true);
                _loadedFingerprint = Fingerprint(bytes);
                using var document = JsonDocument.Parse(bytes);
                if (document.RootElement.ValueKind != JsonValueKind.Object ||
                    !document.RootElement.TryGetProperty("schemaVersion", out var version) ||
                    version.ValueKind != JsonValueKind.Number ||
                    !version.TryGetInt32(out var schema))
                    return Block("SettingsFileInvalid");

                if (schema != AppSettings.CurrentSchemaVersion)
                    return Block("SettingsSchemaUnsupported");

                var settings = JsonSerializer.Deserialize<AppSettings>(bytes, JsonOptions);
                if (settings is null) return Block("SettingsFileInvalid");
                if (!document.RootElement.TryGetProperty("sensitiveMode", out _))
                {
                    var root = document.RootElement;
                    bool wasTemporary = root.TryGetProperty("allowSensitiveHistory", out var temporary) && temporary.GetBoolean();
                    settings = settings with
                    {
                        SensitiveMode = wasTemporary ? SensitiveHistoryMode.Temporary : SensitiveHistoryMode.Skip,
                        ExcludePasswordManagers = !root.TryGetProperty("excludePasswordManagers", out var managers) || managers.GetBoolean()
                    };
                }
                return new(settings.Normalize(), null, true);
            }
            catch (InvalidOperationException) { return Block("SettingsFileInvalid"); }
            catch (JsonException) { return Block("SettingsFileInvalid"); }
            catch (InvalidDataException) { return Block("SettingsFileInvalid"); }
            catch (Exception ex) when (IsFileError(ex)) { return Block("SettingsReadFailed"); }
        }
    }

    public SettingsSaveResult Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        lock (_gate)
        {
            if (!_loaded) Load();
            if (_blockedReason is not null) return new(false, _blockedReason);

            string? temporaryPath = null;
            try
            {
                var normalized = settings.Normalize();
                var bytes = JsonSerializer.SerializeToUtf8Bytes(normalized, JsonOptions);
                if (bytes.Length > MaximumFileBytes) return new(false, "SettingsWriteFailed");

                var existing = ReadExisting();
                if ((existing is null ? null : Fingerprint(existing)) != _loadedFingerprint)
                {
                    _blockedReason = "SettingsChangedExternally";
                    return new(false, _blockedReason);
                }

                temporaryPath = Path.Combine(Path.GetDirectoryName(_path)!,
                    ".settings-" + Guid.NewGuid().ToString("N") + ".tmp");
                using (var stream = new FileStream(temporaryPath, FileMode.CreateNew,
                    FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
                {
                    stream.Write(bytes);
                    stream.Flush(flushToDisk: true);
                }

                // Do not silently replace a file edited while the temporary was being written.
                var latest = ReadExisting();
                if ((latest is null ? null : Fingerprint(latest)) != _loadedFingerprint)
                {
                    _blockedReason = "SettingsChangedExternally";
                    return new(false, _blockedReason);
                }

                if (existing is null)
                    File.Move(temporaryPath, _path, overwrite: false);
                else
                    File.Replace(temporaryPath, _path, destinationBackupFileName: null);

                temporaryPath = null;
                _loadedFingerprint = Fingerprint(bytes);
                return new(true, null);
            }
            catch (NotSupportedException) { return new(false, "SettingsSchemaUnsupported"); }
            catch (Exception ex) when (IsFileError(ex) || ex is InvalidDataException or JsonException)
            {
                return new(false, "SettingsWriteFailed");
            }
            finally
            {
                // This is only our uniquely named unfinished temporary, never a user's file.
                if (temporaryPath is not null)
                {
                    try { File.Delete(temporaryPath); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }
    }

    private SettingsLoadResult Block(string reason)
    {
        _blockedReason = reason;
        return new(new AppSettings(), reason, false);
    }

    private byte[]? ReadExisting()
    {
        FileStream stream;
        try { stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read); }
        catch (FileNotFoundException) { return null; }
        using (stream)
        {
            if (stream.Length > MaximumFileBytes) throw new InvalidDataException();
            var bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            return bytes;
        }
    }

    private static string Fingerprint(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private static bool IsFileError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or System.Security.SecurityException;
}

