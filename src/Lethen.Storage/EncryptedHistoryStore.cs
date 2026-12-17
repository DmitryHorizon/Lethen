using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using Lethen.Core;

namespace Lethen.Storage;

/// <summary>Experimental encrypted snapshot. Existing SQLite history is never opened by this store.</summary>
public sealed partial class EncryptedHistoryStore : IDisposable
{
    private const string FileName = "history.lethen";
    private const int SaltSize = 16, NonceSize = 12, TagSize = 16, HeaderSize = 8 + SaltSize + NonceSize;
    private const int MaximumFileBytes = 128 * 1024 * 1024;
    private const int Iterations = 600_000;
    private static ReadOnlySpan<byte> Magic => "LTHNENC1"u8;
    private static readonly JsonSerializerOptions Json = new() { MaxDepth = 16, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly string _path;
    private readonly byte[] _salt, _key;
    private byte[]? _slots;
    private byte[]? _fingerprint;
    private HistoryArchive? _initialArchive;
    private bool _disposed;

    private EncryptedHistoryStore(string path, byte[] salt, byte[] key, byte[]? fingerprint, HistoryArchive? archive)
    {
        _path = path;
        _salt = salt;
        _key = key;
        _fingerprint = fingerprint;
        _initialArchive = archive;
    }

    public static bool Exists(string directory)
    {
        try { File.GetAttributes(Path.Combine(directory, FileName)); return true; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    public static EncryptedHistoryStore Open(string directory, ReadOnlySpan<char> password, bool create)
    {
        if (password.IsEmpty || password.Length > 1024) throw new ArgumentException("Invalid password length");
        string path = Path.GetFullPath(Path.Combine(directory, FileName));
        if (create && Exists(directory)) throw new IOException("An encrypted archive already exists");

        var file = create ? null : ReadFile(path);
        if (file is not null && (file.Length <= HeaderSize + TagSize || !file.AsSpan(0, Magic.Length).SequenceEqual(Magic)))
            throw new InvalidDataException();
        var salt = file is null ? RandomNumberGenerator.GetBytes(SaltSize) : file.AsSpan(Magic.Length, SaltSize).ToArray();
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        try
        {
            if (file is null) return new(path, salt, key, null, null);
            var archive = Decrypt(file, key);
            return new(path, salt, key, SHA256.HashData(file), archive);
        }
        catch
        {
            CryptographicOperations.ZeroMemory(key);
            throw;
        }
    }

    public HistoryArchive? TakeInitialArchive()
    {
        var archive = _initialArchive;
        _initialArchive = null;
        return archive;
    }

    public HistoryArchiveSaveResult Save(HistoryArchive archive) => Save(archive, false);

    private HistoryArchiveSaveResult Save(HistoryArchive archive, bool converting)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using var json = new MemoryStream();
        try
        {
            SQLiteHistoryStore.ValidateArchive(archive);
            JsonSerializer.Serialize(json, archive, Json);
            int headerSize = _slots is null ? HeaderSize : ProtectedHeaderSize;
            if (json.Length > MaximumFileBytes - headerSize - TagSize)
                return new(false, "HistoryStorageCapacity");

            int nonceOffset = _slots is null ? Magic.Length + SaltSize : Magic.Length;
            var file = new byte[headerSize + TagSize + (int)json.Length];
            if (_slots is null)
            {
                Magic.CopyTo(file);
                _salt.CopyTo(file, Magic.Length);
            }
            else
            {
                ProtectedMagic.CopyTo(file);
                _slots.CopyTo(file, ProtectedPrefixSize);
            }
            var nonce = file.AsSpan(nonceOffset, NonceSize);
            RandomNumberGenerator.Fill(nonce);
            using (var aes = new AesGcm(_key, TagSize))
                aes.Encrypt(nonce, json.GetBuffer().AsSpan(0, (int)json.Length), file.AsSpan(headerSize + TagSize),
                    file.AsSpan(headerSize, TagSize), file.AsSpan(0, _slots is null ? HeaderSize : ProtectedPrefixSize));

            return Commit(file, converting);
        }
        catch (InvalidDataException) { return new(false, "HistoryStorageInvalid"); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException or CryptographicException)
        { return new(false, "HistoryStorageUnavailable"); }
        finally
        {
            CryptographicOperations.ZeroMemory(json.GetBuffer().AsSpan(0, (int)json.Length));
        }
    }

    private HistoryArchiveSaveResult Commit(byte[] file, bool converting = false)
    {
        string? temporary = null;
        try
        {
            string candidate = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            using (var stream = new FileStream(candidate, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                temporary = candidate;
                stream.Write(file);
                stream.Flush(flushToDisk: true);
            }
            if (!MatchesCurrent() || (converting && HasSQLiteSidecars(_path)))
                return new(false, "HistoryStorageChanged");
            if (_fingerprint is null) File.Move(temporary, _path, overwrite: false);
            else File.Replace(temporary, _path, destinationBackupFileName: null);
            temporary = null;
            _fingerprint = SHA256.HashData(file);
            return new(true, null);
        }
        finally
        {
            if (temporary is not null)
            {
                try { File.Delete(temporary); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
            }
        }
    }

    private static byte[] ReadFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > MaximumFileBytes) throw new InvalidDataException();
        var file = new byte[(int)stream.Length];
        stream.ReadExactly(file);
        return file;
    }

    private bool MatchesCurrent()
    {
        if (_fingerprint is null) return !File.Exists(_path);
        try
        {
            using var stream = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read);
            return stream.Length <= MaximumFileBytes && CryptographicOperations.FixedTimeEquals(SHA256.HashData(stream), _fingerprint);
        }
        catch (FileNotFoundException) { return false; }
    }

    private static HistoryArchive Decrypt(byte[] file, byte[] key, bool protectedProfile = false)
    {
        int headerSize = protectedProfile ? ProtectedHeaderSize : HeaderSize;
        int nonceOffset = protectedProfile ? Magic.Length : Magic.Length + SaltSize;
        var plain = new byte[file.Length - headerSize - TagSize];
        try
        {
            using (var aes = new AesGcm(key, TagSize))
                aes.Decrypt(file.AsSpan(nonceOffset, NonceSize), file.AsSpan(headerSize + TagSize),
                    file.AsSpan(headerSize, TagSize), plain, file.AsSpan(0, protectedProfile ? ProtectedPrefixSize : HeaderSize));
            var archive = JsonSerializer.Deserialize<HistoryArchive>(plain, Json) ?? throw new InvalidDataException();
            if (archive.SchemaVersion == 5) archive = archive with { SchemaVersion = HistoryArchive.CurrentSchemaVersion, StartupEventId = null };
            SQLiteHistoryStore.ValidateArchive(archive);
            return archive;
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    public void Dispose()
    {
        _disposed = true;
        _initialArchive = null;
        CryptographicOperations.ZeroMemory(_key);
    }
}
