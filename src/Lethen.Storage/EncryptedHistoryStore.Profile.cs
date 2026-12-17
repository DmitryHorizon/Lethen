using System.Security.Cryptography;
using Lethen.Core;

namespace Lethen.Storage;

public sealed partial class EncryptedHistoryStore
{
    private const int KeySize = 32;
    private const int SlotSize = SaltSize + NonceSize + KeySize + TagSize;
    private const int ProtectedPrefixSize = 8 + NonceSize;
    private const int ProtectedHeaderSize = ProtectedPrefixSize + 2 * SlotSize;
    private static ReadOnlySpan<byte> ProtectedMagic => "LTHNENC2"u8;

    public static bool IsProtectedProfile(string directory)
    {
        try
        {
            using var stream = File.OpenRead(ProfilePath(directory));
            Span<byte> signature = stackalloc byte[8];
            return stream.Length >= signature.Length && stream.ReadAtLeast(signature, signature.Length, false) == signature.Length &&
                signature.SequenceEqual(ProtectedMagic);
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    public static string NewRecoveryKey() => Convert.ToHexString(RandomNumberGenerator.GetBytes(KeySize));

    public static EncryptedHistoryStore ProtectProfile(string directory, HistoryArchive archive, ReadOnlySpan<char> password,
        string recoveryKey)
    {
        string path = ProfilePath(directory);
        if (HasSQLiteSidecars(path)) throw new IOException("SQLite has active auxiliary files");
        byte[]? fingerprint = null;
        if (File.Exists(path))
        {
            using var existing = File.OpenRead(path);
            ReadOnlySpan<byte> sqlite = "SQLite format 3\0"u8;
            Span<byte> signature = stackalloc byte[sqlite.Length];
            if (existing.ReadAtLeast(signature, signature.Length, false) != signature.Length || !signature.SequenceEqual(sqlite))
                throw new InvalidDataException();
            existing.Position = 0;
            fingerprint = SHA256.HashData(existing);
        }
        var key = RandomNumberGenerator.GetBytes(KeySize);
        var store = new EncryptedHistoryStore(path, [], key, fingerprint, null);
        try
        {
            store._slots = new byte[2 * SlotSize];
            Wrap(store._slots.AsSpan(0, SlotSize), key, password, recovery: false);
            Wrap(store._slots.AsSpan(SlotSize), key, recoveryKey, recovery: true);
            if (!store.Save(archive, converting: true).Success) throw new IOException("History protection could not be saved");
            return store;
        }
        catch { store.Dispose(); throw; }
    }

    public static EncryptedHistoryStore OpenProtectedProfile(string directory, ReadOnlySpan<char> secret, bool recovery = false)
    {
        string path = ProfilePath(directory);
        var file = ReadFile(path);
        if (file.Length <= ProtectedHeaderSize + TagSize || !file.AsSpan().StartsWith(ProtectedMagic))
            throw new InvalidDataException();
        var slots = file.AsSpan(ProtectedPrefixSize, 2 * SlotSize).ToArray();
        var key = new byte[KeySize];
        try
        {
            TransformSlot(slots.AsSpan(recovery ? SlotSize : 0, SlotSize), key, secret, recovery, encrypt: false);
            return new EncryptedHistoryStore(path, [], key, SHA256.HashData(file), Decrypt(file, key, protectedProfile: true))
            { _slots = slots };
        }
        catch { CryptographicOperations.ZeroMemory(key); throw; }
    }

    public static bool MatchesProfilePassword(string directory, ReadOnlySpan<char> password)
    {
        Span<byte> header = stackalloc byte[ProtectedHeaderSize];
        using var stream = File.OpenRead(ProfilePath(directory));
        if (stream.ReadAtLeast(header, header.Length, false) != header.Length || !header.StartsWith(ProtectedMagic))
            throw new InvalidDataException();
        var key = new byte[KeySize];
        try
        {
            TransformSlot(header.Slice(ProtectedPrefixSize, SlotSize), key, password, recovery: false, encrypt: false);
            return true;
        }
        catch (AuthenticationTagMismatchException) { return false; }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    public void ChangeProfilePassword(ReadOnlySpan<char> current, ReadOnlySpan<char> replacement, string? recoveryKey = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_slots is null) throw new InvalidOperationException();
        var unlocked = new byte[KeySize];
        try
        {
            TransformSlot(_slots.AsSpan(0, SlotSize), unlocked, current, recovery: false, encrypt: false);
            if (!CryptographicOperations.FixedTimeEquals(_key, unlocked)) throw new CryptographicException();
            UpdateCredentials(replacement, recoveryKey);
        }
        finally { CryptographicOperations.ZeroMemory(unlocked); }
    }

    public void ResetProfilePassword(ReadOnlySpan<char> password) => UpdateCredentials(password, null);

    private void UpdateCredentials(ReadOnlySpan<char> password, string? recoveryKey)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_slots is null) throw new InvalidOperationException();
        var file = ReadFile(_path);
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(file), _fingerprint!))
            throw new IOException("History changed");
        if (recoveryKey is not null)
        {
            ReplaceRecoveryCredential(file, password, recoveryKey);
            return;
        }
        Wrap(file.AsSpan(ProtectedPrefixSize, SlotSize), _key, password, recovery: false);
        CommitCredentials(file);
    }

    private void ReplaceRecoveryCredential(byte[] file, ReadOnlySpan<char> password, string recoveryKey)
    {
        var replacement = RandomNumberGenerator.GetBytes(KeySize);
        var plain = new byte[file.Length - ProtectedHeaderSize - TagSize];
        try
        {
            var nonce = file.AsSpan(ProtectedMagic.Length, NonceSize);
            var associatedData = file.AsSpan(0, ProtectedPrefixSize);
            var tag = file.AsSpan(ProtectedHeaderSize, TagSize);
            var payload = file.AsSpan(ProtectedHeaderSize + TagSize);
            using (var aes = new AesGcm(_key, TagSize)) aes.Decrypt(nonce, payload, tag, plain, associatedData);
            Wrap(file.AsSpan(ProtectedPrefixSize, SlotSize), replacement, password, recovery: false);
            Wrap(file.AsSpan(ProtectedPrefixSize + SlotSize, SlotSize), replacement, recoveryKey, recovery: true);
            RandomNumberGenerator.Fill(nonce);
            using (var aes = new AesGcm(replacement, TagSize)) aes.Encrypt(nonce, plain, payload, tag, associatedData);
            CommitCredentials(file);
            replacement.CopyTo(_key, 0);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
            CryptographicOperations.ZeroMemory(replacement);
        }
    }

    private void CommitCredentials(byte[] file)
    {
        if (!Commit(file).Success) throw new IOException("Password change could not be saved");
        file.AsSpan(ProtectedPrefixSize, 2 * SlotSize).CopyTo(_slots);
    }

    public void BackupProtectedProfile(string destination)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_slots is null) throw new InvalidOperationException();
        var bytes = ReadFile(_path);
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(bytes), _fingerprint!))
            throw new IOException("History changed");
        string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        bool created = false;
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, destination, overwrite: false);
            created = false;
        }
        finally
        {
            if (created)
            {
                try { File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }

    private static void Wrap(Span<byte> slot, byte[] key, ReadOnlySpan<char> secret, bool recovery)
    {
        RandomNumberGenerator.Fill(slot[..(SaltSize + NonceSize)]);
        TransformSlot(slot, key, secret, recovery, encrypt: true);
    }

    private static void TransformSlot(Span<byte> slot, byte[] key, ReadOnlySpan<char> secret, bool recovery, bool encrypt)
    {
        Span<byte> wrappingKey = stackalloc byte[KeySize];
        try
        {
            var salt = slot[..SaltSize];
            if (recovery)
            {
                if (secret.Length != 2 * KeySize || Convert.FromHexString(secret, wrappingKey, out _, out int written) !=
                    System.Buffers.OperationStatus.Done || written != KeySize)
                    throw new FormatException("Invalid recovery key");
            }
            else
            {
                if (secret.Length == 0 || secret.Length > 1024)
                    throw new ArgumentException("Invalid password length");
                Rfc2898DeriveBytes.Pbkdf2(secret, salt, wrappingKey, Iterations, HashAlgorithmName.SHA256);
            }
            Span<byte> purpose = stackalloc byte[9];
            ProtectedMagic.CopyTo(purpose);
            purpose[8] = recovery ? (byte)1 : (byte)0;
            var nonce = slot.Slice(SaltSize, NonceSize);
            var wrapped = slot.Slice(SaltSize + NonceSize, KeySize);
            var tag = slot[^TagSize..];
            using var aes = new AesGcm(wrappingKey, TagSize);
            if (encrypt) aes.Encrypt(nonce, key, wrapped, tag, purpose);
            else aes.Decrypt(nonce, wrapped, tag, key, purpose);
        }
        finally { CryptographicOperations.ZeroMemory(wrappingKey); }
    }

    private static string ProfilePath(string directory) => Path.GetFullPath(Path.Combine(directory, "history.db"));

    private static bool HasSQLiteSidecars(string path) =>
        File.Exists(path + "-journal") || File.Exists(path + "-wal") || File.Exists(path + "-shm");
}
