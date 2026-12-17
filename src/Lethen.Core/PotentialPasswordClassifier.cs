namespace Lethen.Core;

/// <summary>Supplementary heuristic: deliberately permits false positives and misses.
/// No network, dictionary, or claim of identifying arbitrary passwords.</summary>
public static class PotentialPasswordClassifier
{
    public static bool IsPotentialPassword(string? value)
    {
        if(string.IsNullOrWhiteSpace(value)) return false;
        string text=value.Trim();
        if(text.Length is < 10 or > 256 || text.Any(char.IsWhiteSpace)) return false;
        // Do not label ordinary URLs, file paths, markup, or non-ASCII prose by entropy.
        if(text.Contains('/') || text.Contains('\\') || text.Contains('<') || text.Contains('>') ||
           text.Contains(':') || text.Any(c=>c>127) || Uri.TryCreate(text,UriKind.Absolute,out _)) return false;
        bool lower=text.Any(char.IsAsciiLetterLower), upper=text.Any(char.IsAsciiLetterUpper);
        bool digit=text.Any(char.IsAsciiDigit), symbol=text.Any(c=>!char.IsAsciiLetterOrDigit(c));
        return text.Length>=12 && lower && upper && digit ||
               text.Length>=10 && digit && symbol && (lower || upper);
    }
}
