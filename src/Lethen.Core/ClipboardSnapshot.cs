namespace Lethen.Core;

public sealed record ClipboardSnapshot(uint Sequence, string? SourcePath,
    IReadOnlyDictionary<string, byte[]> Formats, string? PlainText = null, string? Kind = null);

