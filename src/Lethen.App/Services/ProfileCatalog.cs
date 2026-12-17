using System.IO;
using Lethen.Storage;

namespace Lethen.App.Services;

internal sealed record LocalProfile(string Name, string Directory)
{
    internal string DataDirectory => Path.Combine(Directory, "Data");
    internal bool IsProtected => EncryptedHistoryStore.IsProtectedProfile(DataDirectory);
}

internal sealed class AmbiguousProfilePasswordException : Exception { }

internal sealed class ProfileCatalog(string root, Localization text)
{
    private readonly string _mainName = text["ProfilesMain"];
    private readonly string _unprotectedName = text["ProfilesUnprotected"];
    private string ProfilesDirectory => Path.Combine(root, "Profiles");
    private string MainRemovedMarker => Path.Combine(root, "main.removed");
    internal LocalProfile Main => new(ReadName(root) ?? _mainName, root);
    internal LocalProfile Unprotected => new(_unprotectedName, Path.Combine(root, "Unprotected"));

    internal static string ResolveRoot(string installation)
    {
        string trial = Path.Combine(installation, "ProtectionTestProfile");
        if (!Directory.Exists(trial)) return installation;

        // Previous published versions use the portable root. Keep trial profiles in place
        // when upgrading an experimental copy with no parallel portable profile.
        string[] portableState = ["Data", "Modules", "Profiles", "Unprotected", "settings.json", "history.db",
            "name.txt", "main.removed", "startup-profile.txt"];
        return portableState.Any(name => Path.Exists(Path.Combine(installation, name))) ? installation : trial;
    }

    internal IReadOnlyList<LocalProfile> List()
    {
        var profiles = new List<LocalProfile>();
        if (!File.Exists(MainRemovedMarker)) profiles.Add(Main);
        if (Directory.Exists(ProfilesDirectory))
        {
            foreach (string directory in Directory.EnumerateDirectories(ProfilesDirectory))
            {
                if (!Guid.TryParseExact(Path.GetFileName(directory), "N", out _)) continue;
                if (ReadName(directory) is {} name) profiles.Add(new LocalProfile(name, directory));
            }
        }
        return profiles;
    }

    internal IReadOnlyList<LocalProfile> WithoutPassword(IReadOnlyList<LocalProfile> profiles)
    {
        var ordinary = profiles.Where(profile => !profile.IsProtected).ToArray();
        return ordinary.Length == 0 ? [Unprotected] : ordinary;
    }

    internal IReadOnlyList<LocalProfile> LoginProfiles(IReadOnlyList<LocalProfile> profiles, IReadOnlyList<LocalProfile> plain) =>
        plain[0].Directory == Unprotected.Directory ? [..profiles, Unprotected] : profiles;

    internal IReadOnlyList<LocalProfile> ManageableProfiles()
    {
        var profiles = List();
        return Directory.Exists(Unprotected.Directory) ? [..profiles, Unprotected] : profiles;
    }

    internal void Delete(LocalProfile requested)
    {
        var profile = ManageableProfiles().SingleOrDefault(candidate => candidate.Directory == requested.Directory);
        if (profile is null || profile.Name != requested.Name) throw new InvalidOperationException();
        RequireLocalEntry(root);
        if (profile.Directory != root)
        {
            var directory = Path.GetFullPath(profile.Directory);
            var parent = profile.Directory == Unprotected.Directory ? root : ProfilesDirectory;
            if (!string.Equals(Path.GetDirectoryName(directory), Path.GetFullPath(parent), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException();
            RequireLocalEntry(parent);
            RequireLocalTree(directory);
            var metadata = Path.Combine(directory, "name.txt");
            foreach (string entry in Directory.EnumerateFileSystemEntries(directory))
            {
                if (!string.Equals(entry, metadata, StringComparison.OrdinalIgnoreCase)) DeleteEntry(entry);
            }
            File.Delete(metadata);
            Directory.Delete(directory);
            return;
        }

        // The original profile shares its directory with the profile catalog.
        // Remove only the profile's own state, leaving other profiles and preferences intact.
        var folders = new[] { "Data", "Modules" }.Select(name => Path.Combine(root, name)).Where(Directory.Exists).ToArray();
        var files = new[] { "settings.json", "history.db", "history.db-journal", "history.db-wal", "history.db-shm", "name.txt" }
            .Select(name => Path.Combine(root, name)).Where(File.Exists).ToArray();
        foreach (string folder in folders) RequireLocalTree(folder);
        foreach (string file in files) RequireLocalEntry(file);
        foreach (string folder in folders) Directory.Delete(folder, recursive: true);
        foreach (string file in files) File.Delete(file);
        using var marker = new FileStream(MainRemovedMarker, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        marker.Flush(flushToDisk: true);
    }

    private static void DeleteEntry(string path)
    {
        if ((RequireLocalEntry(path) & FileAttributes.Directory) != 0) Directory.Delete(path, recursive: true);
        else File.Delete(path);
    }

    private static FileAttributes RequireLocalEntry(string path)
    {
        var attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("Profile contains a linked filesystem entry");
        return attributes;
    }

    private static void RequireLocalTree(string path)
    {
        if ((RequireLocalEntry(path) & FileAttributes.Directory) == 0) return;
        foreach (string child in Directory.EnumerateFileSystemEntries(path)) RequireLocalTree(child);
    }

    private static string? ReadName(string directory)
    {
        string metadata = Path.Combine(directory, "name.txt");
        if (!File.Exists(metadata)) return null;
        using var stream = File.OpenRead(metadata);
        if (stream.Length > 512) return null;
        using var reader = new StreamReader(stream);
        string name = reader.ReadToEnd();
        return ValidName(name) ? name : null;
    }

    private bool CanUseName(string name, string? currentDirectory) => ValidName(name) &&
        !name.Equals(Unprotected.Name, StringComparison.OrdinalIgnoreCase) &&
        !List().Any(profile => profile.Directory != currentDirectory && profile.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    internal bool CanCreate(string name) => CanUseName(name, null);

    internal bool CanRename(string directory, string name) =>
        directory != Unprotected.Directory && List().Any(profile => profile.Directory == directory) && CanUseName(name, directory);

    internal void Rename(string directory, string name)
    {
        if (!CanRename(directory, name)) throw new InvalidOperationException();
        string metadata = Path.Combine(directory, "name.txt");
        string temporary = metadata + "." + Guid.NewGuid().ToString("N") + ".tmp";
        bool created = false;
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                using (var writer = new StreamWriter(stream, leaveOpen: true)) writer.Write(name);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, metadata, overwrite: true);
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

    internal LocalProfile NewProfile(string name) =>
        new(name, Path.Combine(ProfilesDirectory, Guid.NewGuid().ToString("N")));

    internal void Register(LocalProfile profile, Action<string>? prepare = null)
    {
        if (!CanCreate(profile.Name)) throw new InvalidOperationException();
        string stage = profile.Directory + "." + Guid.NewGuid().ToString("N") + ".pending";
        Directory.CreateDirectory(stage);
        prepare?.Invoke(Path.Combine(stage, "Data"));
        File.WriteAllText(Path.Combine(stage, "name.txt"), profile.Name);
        Directory.Move(stage, profile.Directory);
    }

    internal static bool ValidName(string name) =>
        name.Length is > 0 and <= 48 && !name.Any(char.IsControl);

    internal (LocalProfile? Profile, EncryptedHistoryStore? Store) OpenByPassword(char[] password)
    {
        LocalProfile? match = null;
        foreach (var profile in List())
        {
            if (!profile.IsProtected || !EncryptedHistoryStore.MatchesProfilePassword(profile.DataDirectory, password)) continue;
            if (match is not null) throw new AmbiguousProfilePasswordException();
            match = profile;
        }
        return match is null ? (null, null) : (match, EncryptedHistoryStore.OpenProtectedProfile(match.DataDirectory, password));
    }
}
