namespace Lethen.Core;
public sealed class CapturePolicy
{
    private readonly HashSet<string> _excluded;
    private readonly bool _excludePasswordManagers;
    // Filename matching is a convenience heuristic, not authenticated app identity.
    private static readonly HashSet<string> PasswordManagers = new(StringComparer.OrdinalIgnoreCase)
        { "Bitwarden.exe", "1Password.exe", "KeePass.exe", "KeePassXC.exe", "LastPass.exe", "Dashlane.exe" };
    public CapturePolicy(IEnumerable<string>? excludedApplications=null, bool excludePasswordManagers=false)
    {
        _excludePasswordManagers=excludePasswordManagers;
        _excluded=new(StringComparer.OrdinalIgnoreCase);
        foreach(var path in excludedApplications ?? []) {
            var normalized=Normalize(path);
            if(normalized is not null) _excluded.Add(normalized);
        }
    }
    public bool IsExcluded(string? sourcePath)
    {
        var normalized=Normalize(sourcePath);
        return normalized is not null && (_excluded.Contains(normalized) ||
            _excludePasswordManagers && PasswordManagers.Contains(Path.GetFileName(normalized)));
    }
    private static string? Normalize(string? value)
    {
        if(string.IsNullOrWhiteSpace(value))return null;
        try { return Path.GetFullPath(value).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar); }
        catch(Exception ex) when(ex is ArgumentException or NotSupportedException or PathTooLongException) {return null;}
    }
}

