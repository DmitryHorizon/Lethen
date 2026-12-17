namespace Lethen.Core;

/// <summary>Stable identifiers only: no paths, markup, arbitrary font glyphs or URLs.</summary>
public static class CollectionIcon
{
    public static IReadOnlyList<string> BuiltinIds {get;}=Array.AsReadOnly(new[]{
        "folder","work","home","person","star","heart","book","education",
        "code","terminal","palette","image","camera","music","video","game",
        "plane","shopping","wallet","idea","note","coffee","tools","archive"});
    public static bool IsValid(string? value)
    {
        if(value is null||value.Length>80)return false;
        if(BuiltinIds.Contains(value,StringComparer.Ordinal))return true;
        if(!value.StartsWith("emoji:",StringComparison.Ordinal)||value.Length<7)return false;
        foreach(char c in value.AsSpan(6))if(!char.IsAsciiLetterOrDigit(c)&&c is not ('_' or '-'))return false;
        return true;
    }
    public static string Normalize(string? value)=>IsValid(value)?value!:"folder";
}
