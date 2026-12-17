namespace Lethen.Core;

/// <summary>Untrusted persistence transfer object; restore always applies current admission policy.</summary>
public sealed record HistoryArchive(int SchemaVersion,IReadOnlyList<HistoryCollection> Collections,IReadOnlyList<HistoryRecord> Entries)
{
    public const int CurrentSchemaVersion=6;
    public Guid? BootSessionId { get; init; }
    public int? BootSequence { get; init; }
    public long? StartupEventId { get; init; }
    public const int MaximumCollections=500;
}

public sealed record HistoryRecord(Guid Id,DateTimeOffset CreatedUtc,bool IsPinned,string? SourcePath,
    IReadOnlyDictionary<string,byte[]> Formats,IReadOnlyList<Guid> CollectionIds,bool IsSensitive=false,DateTimeOffset? ExpiresAtUtc=null);

public delegate bool ArchivePayloadValidator(IReadOnlyDictionary<string,byte[]> formats,out string plainText,out string kind);
