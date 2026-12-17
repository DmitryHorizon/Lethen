using System.Collections.ObjectModel;
namespace Lethen.Core;
public sealed class HistoryEntry
{
    private readonly Dictionary<string,byte[]> _formats;
    private Guid[] _collectionIds=[];
    public Guid Id {get;}=Guid.NewGuid();
    public DateTimeOffset CreatedUtc {get;}
    internal long CreatedTimestamp {get;}
    public DateTimeOffset LastSeenUtc {get; internal set;}
    public string Kind {get;}
    public string Text {get;}
    public string Preview {get;}
    public string? SourcePath {get;}
    public long ByteCount {get;}
    public bool HasFormat(string name) => _formats.ContainsKey(name);
    public bool IsPinned {get; internal set;}
    public bool IsProtected=>IsPinned||_collectionIds.Length>0;
    public bool IsFavorite {get; internal set;}
    public IReadOnlyCollection<Guid> CollectionIds => _collectionIds.ToArray();
    // Store calls this while holding its mutation gate. Readers receive an independent snapshot.
    internal bool SetCollection(Guid collectionId,bool included)
    {
        bool exists=Array.IndexOf(_collectionIds,collectionId)>=0;
        if(exists==included)return false;
        _collectionIds=included?[.._collectionIds,collectionId]:_collectionIds.Where(id=>id!=collectionId).ToArray();
        return true;
    }
    public bool IsSensitive {get;}
    public DateTimeOffset? ExpiresAtUtc {get;}
    internal long? ExpiryTimestamp {get;}
    internal DateTimeOffset? SensitiveSinceUtc {get;}
    internal long? SensitiveSinceTimestamp {get;}
    // Consumers cannot change the stored payload through an array reference.
    public IReadOnlyDictionary<string,byte[]> Formats => new ReadOnlyDictionary<string,byte[]>(
        _formats.ToDictionary(p=>p.Key,p=>(byte[])p.Value.Clone(),StringComparer.Ordinal));
    internal IReadOnlyDictionary<string,byte[]> StoredFormats=>_formats;
    internal string Fingerprint {get;}
    internal HistoryEntry(Dictionary<string,byte[]> formats,string kind,string text,long bytes,string fingerprint,
        bool sensitive=false,int sensitiveSeconds=30,string? sourcePath=null)
    {
        _formats=formats;Kind=kind;Text=text;ByteCount=bytes;Fingerprint=fingerprint;SourcePath=sourcePath;
        Preview=text.Length<=240?text:SafePreview(text);
        CreatedUtc=LastSeenUtc=DateTimeOffset.UtcNow;
        CreatedTimestamp=System.Diagnostics.Stopwatch.GetTimestamp();
        IsSensitive=sensitive;
        if(sensitive) {
            SensitiveSinceUtc=CreatedUtc;SensitiveSinceTimestamp=CreatedTimestamp;
            ExpiresAtUtc=CreatedUtc.AddSeconds(sensitiveSeconds);
            ExpiryTimestamp=CreatedTimestamp+
                (long)(sensitiveSeconds*(double)System.Diagnostics.Stopwatch.Frequency);
        }
    }
    private static string SafePreview(string text)
    {
        int size=240;
        if(char.IsHighSurrogate(text[size-1]))size--;
        return text[..size]+"…";
    }
    // Immutable replacement: retain identity, chronology and independent user metadata.
    internal HistoryEntry(HistoryEntry original,Dictionary<string,byte[]> formats,string kind,string text,
        long bytes,string fingerprint,bool sensitive,int sensitiveSeconds)
        :this(formats,kind,text,bytes,fingerprint,sensitive||original.IsSensitive,sensitiveSeconds,original.SourcePath)
    {
        Id=original.Id;CreatedUtc=original.CreatedUtc;LastSeenUtc=original.LastSeenUtc;
        CreatedTimestamp=original.CreatedTimestamp;
        IsPinned=original.IsPinned;IsFavorite=original.IsFavorite;
        _collectionIds=original._collectionIds.ToArray();
        if(original.IsSensitive){
            SensitiveSinceUtc=original.SensitiveSinceUtc;SensitiveSinceTimestamp=original.SensitiveSinceTimestamp;
            if(original.ExpiresAtUtc<ExpiresAtUtc)ExpiresAtUtc=original.ExpiresAtUtc;
            if(original.ExpiryTimestamp<ExpiryTimestamp)ExpiryTimestamp=original.ExpiryTimestamp;
        }
    }
    // Policy changes replace metadata only; payload arrays remain private and immutable.
    internal HistoryEntry(HistoryEntry original,int sensitiveSeconds)
        :this(original,original._formats,original.Kind,original.Text,original.ByteCount,original.Fingerprint,true,sensitiveSeconds)
    {
        SensitiveSinceUtc=original.SensitiveSinceUtc??original.CreatedUtc;
        SensitiveSinceTimestamp=original.SensitiveSinceTimestamp??original.CreatedTimestamp;
        var utcDeadline=SensitiveSinceUtc.Value.AddSeconds(sensitiveSeconds);
        var timestampDeadline=SensitiveSinceTimestamp.Value+
            (long)(sensitiveSeconds*(double)System.Diagnostics.Stopwatch.Frequency);
        ExpiresAtUtc=original.ExpiresAtUtc is {} previousUtc&&previousUtc<utcDeadline?previousUtc:utcDeadline;
        ExpiryTimestamp=original.ExpiryTimestamp is {} previousTimestamp&&previousTimestamp<timestampDeadline?previousTimestamp:timestampDeadline;
    }
    internal HistoryEntry(HistoryEntry admitted,HistoryRecord record,IEnumerable<Guid> collectionIds,DateTimeOffset now)
        :this(admitted._formats,admitted.Kind,admitted.Text,admitted.ByteCount,admitted.Fingerprint,
            admitted.IsSensitive||record.IsSensitive,sourcePath:admitted.SourcePath)
    {
        Id=record.Id;CreatedUtc=LastSeenUtc=record.CreatedUtc;
        CreatedTimestamp=System.Diagnostics.Stopwatch.GetTimestamp()-
            (long)Math.Min((now-record.CreatedUtc).TotalSeconds*System.Diagnostics.Stopwatch.Frequency,long.MaxValue/2d);
        IsPinned=record.IsPinned;_collectionIds=collectionIds.ToArray();
        if(IsSensitive){
            SensitiveSinceUtc=CreatedUtc;SensitiveSinceTimestamp=CreatedTimestamp;
            ExpiresAtUtc=record.ExpiresAtUtc??record.CreatedUtc.AddSeconds(
                admitted.SensitiveSinceUtc is {} start&&admitted.ExpiresAtUtc is {} deadline?(deadline-start).TotalSeconds:30);
            var remaining=(ExpiresAtUtc.Value-now).TotalSeconds*System.Diagnostics.Stopwatch.Frequency;
            ExpiryTimestamp=System.Diagnostics.Stopwatch.GetTimestamp()+(long)Math.Clamp(remaining,long.MinValue/2d,long.MaxValue/2d);
        }
    }
}


