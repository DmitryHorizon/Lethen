using System.Text.RegularExpressions;
namespace Lethen.Core;

/// <summary>Known structures only; cannot identify every password or numeric OTP.</summary>
public static class SecretClassifier
{
    private static readonly Regex Known = new(
        @"-----BEGIN (?:[A-Z0-9 ]*PRIVATE KEY)-----|\b(?:AKIA|ASIA)[A-Z0-9]{16}\b|\bgh[pousr]_[A-Za-z0-9_]{20,}\b|\bgithub_pat_[A-Za-z0-9_]{20,}\b|\bsk-(?:proj-)?[A-Za-z0-9_-]{20,}\b|\bxox[baprs]-[A-Za-z0-9-]{15,}\b|\bAIza[A-Za-z0-9_-]{30,}\b|\beyJ[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\b|\b(?:api[_-]?key|access[_-]?token|client[_-]?secret|password)\s*[:=]\s*[""']?[^\s""'<>]{8,}",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking,
        TimeSpan.FromMilliseconds(100));
    public static bool IsSecret(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if(text.Length > 4*1024*1024) return true;
        try { return Known.IsMatch(text); }
        catch(RegexMatchTimeoutException) { return true; }
    }
}

