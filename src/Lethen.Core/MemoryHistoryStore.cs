using System.Security.Cryptography;
using System.Text;
namespace Lethen.Core;

public enum TextEditResult { Success,NotFound,Conflict,Unsupported,InvalidText,SensitiveBlocked,CapacityExceeded,Duplicate }

/// <summary>Bounded memory-only history. It never creates a file or calls Clipboard APIs.</summary>
public sealed class MemoryHistoryStore : IDisposable
{
    public const int MaximumEntries=500;
    public const int MaximumCollections=HistoryArchive.MaximumCollections;
    public const long MaximumBytes=32L*1024*1024;
    public const int MaximumItemBytes=8*1024*1024;
    private static readonly HashSet<string> Allowed=new(StringComparer.Ordinal)
        {"UnicodeText","HTML Format","Rich Text Format","PNG","CF_DIB","CF_DIBV5","CF_HDROP"};
    private readonly object _gate=new();
    private readonly List<HistoryEntry> _entries=[];
    private readonly List<HistoryCollection> _collections=[];
    private volatile CapturePolicy _policy;
    private volatile AppSettings _security = new();
    private long _bytes;
    private bool _disposed;
    public event Action? Changed;
    public MemoryHistoryStore(IEnumerable<string>? excludedApplications=null)=>_policy=new(excludedApplications,false);
    public IReadOnlyList<HistoryCollection> Collections {get {lock(_gate)return _collections.ToArray();}}
    public HistoryCollection CreateCollection(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        name=name.Trim();
        if(name.Length is <1 or >64)throw new ArgumentException("Collection name must contain 1–64 characters.",nameof(name));
        HistoryCollection result;
        lock(_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed,this);
            var existing=_collections.FirstOrDefault(x=>string.Equals(x.Name,name,StringComparison.OrdinalIgnoreCase));
            if(existing is not null)return existing;
            if(_collections.Count>=MaximumCollections)throw new InvalidOperationException("HistoryCollectionLimit");
            result=new(Guid.NewGuid(),name);
            _collections.Add(result);
        }
        Changed?.Invoke();
        return result;
    }
    public bool MoveCollection(Guid collectionId, Guid targetId, bool after)
    {
        if(collectionId==targetId)return false;
        lock(_gate)
        {
            if(_disposed)return false;
            int from=_collections.FindIndex(x=>x.Id==collectionId);
            int target=_collections.FindIndex(x=>x.Id==targetId);
            if(from<0||target<0)return false;
            int destination=target+(after?1:0)-(from<target?1:0);
            if(from==destination)return false;
            var collection=_collections[from];
            _collections.RemoveAt(from);_collections.Insert(destination,collection);
        }
        Changed?.Invoke();return true;
    }
    public bool RenameCollection(Guid id,string name)=>ChangeCollection(id,name,null);
    public bool EditCollection(Guid id,string name,string icon)
    {
        if(!CollectionIcon.IsValid(icon))throw new ArgumentException("InvalidCollectionIcon",nameof(icon));
        return ChangeCollection(id,name,icon);
    }
    private bool ChangeCollection(Guid id,string name,string? icon)
    {
        ArgumentNullException.ThrowIfNull(name);
        name=name.Trim();
        if(name.Length is <1 or >64)throw new ArgumentException("Collection name must contain 1–64 characters.",nameof(name));
        lock(_gate)
        {
            if(_disposed)return false;
            int index=_collections.FindIndex(x=>x.Id==id);
            if(index<0||_collections.Any(x=>x.Id!=id&&string.Equals(x.Name,name,StringComparison.OrdinalIgnoreCase)))return false;
            string nextIcon=icon??_collections[index].Icon;
            if(_collections[index].Name==name&&_collections[index].Icon==nextIcon)return true;
            _collections[index]=new(id,name,nextIcon);
        }
        Changed?.Invoke();
        return true;
    }
    public bool DeleteCollection(Guid id)
    {
        lock(_gate)
        {
            if(_disposed||_collections.RemoveAll(x=>x.Id==id)==0)return false;
            foreach(var entry in _entries)entry.SetCollection(id,false);
        }
        Changed?.Invoke();
        return true;
    }
    public void ToggleFavorite(Guid id)
    {
        bool changed=false;
        lock(_gate)
        {
            if(!_disposed && _entries.FirstOrDefault(x=>x.Id==id) is {} entry)
            {entry.IsFavorite=!entry.IsFavorite;changed=true;}
        }
        if(changed)Changed?.Invoke();
    }
    public void SetCollectionMembership(Guid entryId,Guid collectionId,bool included)
    {
        bool changed=false;
        lock(_gate)
        {
            if(!_disposed && _collections.Any(x=>x.Id==collectionId) &&
               _entries.FirstOrDefault(x=>x.Id==entryId) is {} entry)
                changed=entry.SetCollection(collectionId,included);
        }
        if(changed)Changed?.Invoke();
    }
    public void SetCollectionMembershipMany(IEnumerable<Guid> entryIds,Guid collectionId,bool included)
    {
        ArgumentNullException.ThrowIfNull(entryIds);
        var ids=entryIds.ToHashSet();bool changed=false;
        lock(_gate){
            if(_disposed||!_collections.Any(x=>x.Id==collectionId))return;
            foreach(var entry in _entries.Where(x=>ids.Contains(x.Id)))changed|=entry.SetCollection(collectionId,included);
        }
        if(changed)Changed?.Invoke();
    }
    public void SetExcludedApplications(IEnumerable<string>? paths)=>_policy=new(paths,_security.ExcludePasswordManagers);
    public void ConfigureSecurity(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var normalized=settings.Normalize();
        bool changed=false;
        lock(_gate) {
            if(_disposed)return;
            _security=normalized;
            _policy=new(normalized.ExcludedApplications,normalized.ExcludePasswordManagers);
            var now=DateTimeOffset.UtcNow;long timestamp=System.Diagnostics.Stopwatch.GetTimestamp();
            for(int index=_entries.Count-1;index>=0;index--){
                var entry=_entries[index];
                if(!entry.IsProtected&&_policy.IsExcluded(entry.SourcePath)){_entries.RemoveAt(index);changed=true;continue;}
                if (normalized.SensitiveMode == SensitiveHistoryMode.Ordinary) continue;
                bool sensitive=entry.IsSensitive||IsSensitive(entry,normalized.DetectPotentialPasswords);
                if(!sensitive)continue;
                if(normalized.SensitiveMode == SensitiveHistoryMode.Skip&&!entry.IsProtected){_entries.RemoveAt(index);changed=true;continue;}
                var restricted=new HistoryEntry(entry,normalized.SensitiveHistorySeconds);
                if(!restricted.IsProtected&&(restricted.ExpiresAtUtc<=now||restricted.ExpiryTimestamp<=timestamp)){
                    _entries.RemoveAt(index);changed=true;continue;
                }
                if(!entry.IsSensitive||entry.ExpiresAtUtc!=restricted.ExpiresAtUtc||entry.ExpiryTimestamp!=restricted.ExpiryTimestamp){
                    _entries[index]=restricted;changed=true;
                }
            }
            if(changed)_bytes=_entries.Sum(x=>x.ByteCount);
        }
        if(changed)Changed?.Invoke();
    }
    public int PurgeExpired(DateTimeOffset? now=null)
    {
        int removed;
        var utc=now??DateTimeOffset.UtcNow;
        long timestamp=System.Diagnostics.Stopwatch.GetTimestamp();
        lock(_gate) {
            if (_security.SensitiveMode != SensitiveHistoryMode.Temporary) return 0;
            removed=_entries.RemoveAll(x=>x.IsSensitive && !x.IsProtected &&
                (x.ExpiresAtUtc<=utc || now is null && x.ExpiryTimestamp<=timestamp));
            if(removed>0) _bytes=_entries.Sum(x=>x.ByteCount);
        }
        if(removed>0) Changed?.Invoke();
        return removed;
    }
    public bool Move(Guid entryId, Guid targetId, bool after)
    {
        if (entryId == targetId) return false;
        lock (_gate)
        {
            if (_disposed) return false;
            int from = _entries.FindIndex(entry => entry.Id == entryId);
            int target = _entries.FindIndex(entry => entry.Id == targetId);
            if (from < 0 || target < 0) return false;
            int destination = target + (after ? 1 : 0) - (from < target ? 1 : 0);
            if (from == destination) return false;
            var entry = _entries[from];
            _entries.RemoveAt(from);
            _entries.Insert(destination, entry);
        }
        Changed?.Invoke();
        return true;
    }

    public IReadOnlyList<HistoryEntry> Entries {get {PurgeExpired();lock(_gate)return _entries.ToArray();}}
    public IReadOnlyList<HistoryEntry> Find(string query)
    {
        query=(query??"").Trim();
        PurgeExpired();
        lock(_gate)return _entries.Where(x=>query.Length==0||x.Text.Contains(query,StringComparison.OrdinalIgnoreCase)).ToArray();
    }
    public HistoryArchive ExportArchive(IReadOnlySet<Guid> eligibleIds,bool persistPinned,int retentionDays,DateTimeOffset? now=null)
    {
        ArgumentNullException.ThrowIfNull(eligibleIds);ValidateRetention(retentionDays);
        var utc=now??DateTimeOffset.UtcNow;
        lock(_gate){
            if(_disposed)return new(HistoryArchive.CurrentSchemaVersion,[],[]);
            var collections=_collections.ToArray();
            var collectionIds=collections.Select(x=>x.Id).ToHashSet();
            var records=_entries.Where(x=>(x.IsProtected||retentionDays!=0&&eligibleIds.Contains(x.Id))&&
                WithinRetention(x.LastSeenUtc,utc,retentionDays,x.IsProtected)&&(x.IsProtected||!_policy.IsExcluded(x.SourcePath))&&
                (x.IsProtected||_security.SensitiveMode==SensitiveHistoryMode.Ordinary||!x.IsSensitive&&!IsSensitive(x,_security.DetectPotentialPasswords)))
                .Select(x=>{
                    bool sensitive=(x.IsProtected||_security.SensitiveMode!=SensitiveHistoryMode.Ordinary) &&
                        (x.IsSensitive||_security.SensitiveMode!=SensitiveHistoryMode.Ordinary&&IsSensitive(x,_security.DetectPotentialPasswords));
                    return new HistoryRecord(x.Id,sensitive?x.CreatedUtc:x.LastSeenUtc,x.IsPinned,x.SourcePath,x.Formats,
                        x.CollectionIds.Where(collectionIds.Contains).ToArray(),sensitive,
                        sensitive?x.ExpiresAtUtc??x.CreatedUtc.AddSeconds(_security.SensitiveHistorySeconds):null);
                }).ToArray();
            return new(HistoryArchive.CurrentSchemaVersion,collections,records);
        }
    }
    /// <summary>Startup-only import. Existing RAM state is never evicted or merged implicitly.</summary>
    public IReadOnlySet<Guid> RestoreArchive(HistoryArchive archive,bool persistPinned,int retentionDays,
        ArchivePayloadValidator validatePayload,DateTimeOffset? now=null)
    {
        ArgumentNullException.ThrowIfNull(archive);ArgumentNullException.ThrowIfNull(validatePayload);ValidateRetention(retentionDays);
        if(archive.SchemaVersion is not (1 or 2 or 3 or HistoryArchive.CurrentSchemaVersion))throw new NotSupportedException("HistorySchemaUnsupported");
        if(archive.Entries is null||archive.Collections is null||archive.Entries.Count>MaximumEntries||
            archive.Collections.Count>HistoryArchive.MaximumCollections)throw new ArgumentException("HistoryArchiveLimit",nameof(archive));
        var accepted=new HashSet<Guid>();
        AppSettings security;CapturePolicy policy;
        lock(_gate){if(_disposed||_entries.Count!=0||_collections.Count!=0)return accepted;security=_security;policy=_policy;}
        var utc=now??DateTimeOffset.UtcNow;
        var collections=new List<HistoryCollection>();var collectionIds=new HashSet<Guid>();
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var definition in archive.Collections){
            if(definition is null||definition.Id==Guid.Empty||definition.Name is null)continue;
            var name=definition.Name.Trim();
            if(name.Length is <1 or >64||collectionIds.Contains(definition.Id)||!names.Add(name))continue;
            collectionIds.Add(definition.Id);collections.Add(new(definition.Id,name,CollectionIcon.Normalize(definition.Icon)));
        }
        using var admission=new MemoryHistoryStore();
        admission.ConfigureSecurity(security with{SensitiveMode=security.SensitiveMode==SensitiveHistoryMode.Ordinary?SensitiveHistoryMode.Ordinary:SensitiveHistoryMode.Temporary,ExcludedApplications=[],ExcludePasswordManagers=false});
        var restored=new List<HistoryEntry>();var seen=new HashSet<Guid>();long total=0;
        foreach(var record in archive.Entries){
            if(record is null||record.Id==Guid.Empty||!seen.Add(record.Id)||record.CollectionIds is null||
                record.CollectionIds.Count>HistoryArchive.MaximumCollections||record.Formats is null||record.Formats.Count is <1 or >7)continue;
            var memberships=record.CollectionIds.Where(collectionIds.Contains).Distinct().ToArray();
            bool protectedRecord=record.IsPinned||memberships.Length>0;
            if(retentionDays==0&&!protectedRecord||record.IsSensitive&&!protectedRecord||
                record.IsSensitive&&(record.ExpiresAtUtc is null||record.ExpiresAtUtc<=record.CreatedUtc)||
                !record.IsSensitive&&record.ExpiresAtUtc is not null||
                !WithinRetention(record.CreatedUtc,utc,retentionDays,protectedRecord)||!protectedRecord&&policy.IsExcluded(record.SourcePath)||
                record.SourcePath is {Length:>32767}||record.SourcePath is {} source&&!Path.IsPathFullyQualified(source))continue;
            long bytes=0;bool valid=true;
            foreach(var pair in record.Formats){
                if(!Allowed.Contains(pair.Key)||pair.Value is null||pair.Value.Length==0||
                    (bytes+=pair.Value.LongLength)>MaximumItemBytes){valid=false;break;}
            }
            if(!valid||total+bytes>MaximumBytes)continue;
            // Copy before invoking external validation, then Add copies again into independent immutable storage.
            var formats=record.Formats.ToDictionary(x=>x.Key,x=>(byte[])x.Value.Clone(),StringComparer.Ordinal);
            string plainText,kind;
            try{if(!validatePayload(formats,out plainText,out kind))continue;}
            catch(Exception ex)when(ex is FormatException or ArgumentException or InvalidOperationException or OverflowException){continue;}
            int before=admission.Entries.Count;
            if(!admission.Add(new(0,record.SourcePath,formats,plainText,kind))||admission.Entries.Count==before)continue;
            var item=admission.Entries[0];
            if(item.IsSensitive&&!protectedRecord){admission.Remove(item.Id);continue;}
            restored.Add(new(item,record,memberships,utc));total+=item.ByteCount;accepted.Add(record.Id);
        }
        bool changed;
        lock(_gate){
            if(_disposed||_entries.Count!=0||_collections.Count!=0||!ReferenceEquals(security,_security)||!ReferenceEquals(policy,_policy))return new HashSet<Guid>();
            _collections.AddRange(collections);_entries.AddRange(restored);_bytes=total;
            changed=collections.Count>0||restored.Count>0;
        }
        if(changed)Changed?.Invoke();return accepted;
    }
    private static void ValidateRetention(int days)
    {
        if(days is not (-1 or 0 or 1 or 7 or 30))throw new ArgumentOutOfRangeException(nameof(days));
    }
    private static bool WithinRetention(DateTimeOffset created,DateTimeOffset now,int days,bool pinned=false)=>
        created!=default&&created<=now&&(pinned||days==-1||now-created<TimeSpan.FromDays(days));
    public int PurgeRetention(int retentionDays,DateTimeOffset? now=null)
    {
        ValidateRetention(retentionDays);if(retentionDays is -1 or 0)return 0;
        var utc=now??DateTimeOffset.UtcNow;int removed;
        lock(_gate){
            if(_disposed)return 0;
            removed=_entries.RemoveAll(x=>!x.IsProtected&&utc-x.LastSeenUtc>=TimeSpan.FromDays(retentionDays));
            if(removed>0)_bytes=_entries.Sum(x=>x.ByteCount);
        }
        if(removed>0)Changed?.Invoke();return removed;
    }
    public bool Add(ClipboardSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if(_policy.IsExcluded(snapshot.SourcePath)||snapshot.Formats is null||snapshot.Formats.Count==0)return false;
        long bytes=0;
        if(snapshot.PlainText?.Length>MaximumItemBytes/2)return false;
        Dictionary<string,byte[]> formats;
        string text,kind;
        bool sensitive=false;
        var security=_security;
        try {
            // Copy first: classification and stored bytes must describe the same snapshot.
            formats=new(StringComparer.Ordinal);bytes=0;
            foreach(var pair in snapshot.Formats){
                if(formats.Count>=Allowed.Count || !Allowed.Contains(pair.Key) || pair.Value is null)return false;
                bytes+=pair.Value.LongLength;
                if(bytes>MaximumItemBytes)return false;
                formats.Add(pair.Key,(byte[])pair.Value.Clone());
            }
            if(bytes==0)return false;
            bool classify=security.SensitiveMode!=SensitiveHistoryMode.Ordinary;
            var texts=new List<string>();
            if(formats.TryGetValue("UnicodeText",out var unicode))texts.Add(TextPayloadReader.Unicode(unicode));
            if(formats.TryGetValue("HTML Format",out var html)){
                texts.Add(TextPayloadReader.Html(html));
                sensitive|=classify && SecretClassifier.IsSecret(Encoding.UTF8.GetString(html));
            }
            if(formats.TryGetValue("Rich Text Format",out var rtf)){
                texts.Add(TextPayloadReader.Rtf(rtf));
                sensitive|=classify && SecretClassifier.IsSecret(Encoding.Latin1.GetString(rtf));
            }
            if(snapshot.PlainText is not null)texts.Add(snapshot.PlainText);
            sensitive|=classify && texts.Any(SecretClassifier.IsSecret);
            sensitive|=classify && security.DetectPotentialPasswords && texts.Any(PotentialPasswordClassifier.IsPotentialPassword);
            if(sensitive && security.SensitiveMode==SensitiveHistoryMode.Skip)return false;
            text=!string.IsNullOrWhiteSpace(snapshot.PlainText)?snapshot.PlainText:texts.FirstOrDefault(x=>!string.IsNullOrWhiteSpace(x))??"";
            kind=formats.ContainsKey("CF_HDROP")?"Files":
                formats.Keys.Any(k=>k is "PNG" or "CF_DIB" or "CF_DIBV5")?"Image":
                IsWebLink(text)?"Url":
                formats.Keys.Any(k=>k is "HTML Format" or "Rich Text Format")?"RichText":"Text";
            if(text.Length==0)text=kind=="Image"?"Image":kind=="Files"?"Files":"";
            if(text.Length==0)return false;
        }
        catch(Exception ex) when(ex is FormatException or ArgumentException or InvalidOperationException or OverflowException or System.Text.RegularExpressions.RegexMatchTimeoutException){return false;}
        string fingerprint=Fingerprint(formats);
        PurgeExpired();
        bool changed=false;
        lock(_gate)
        {
            if(_disposed || !ReferenceEquals(security,_security) || _policy.IsExcluded(snapshot.SourcePath) ||
               sensitive && _security.SensitiveMode==SensitiveHistoryMode.Skip)return false;
            var duplicate=_entries.FirstOrDefault(x=>x.Fingerprint==fingerprint&&Equal(x.StoredFormats,formats));
            if(duplicate is not null){
                Promote(duplicate);
                changed=true;
            }else{
                // Determine victims before modifying anything, so a pinned-full failure is atomic.
                var victims=new List<HistoryEntry>();long reclaimed=0;
                foreach(var item in _entries.OrderBy(x=>x.LastSeenUtc)){
                    if(_entries.Count-victims.Count<MaximumEntries && _bytes-reclaimed+bytes<=MaximumBytes)break;
                    if(!item.IsProtected){victims.Add(item);reclaimed+=item.ByteCount;}
                }
                if(_entries.Count-victims.Count>=MaximumEntries || _bytes-reclaimed+bytes>MaximumBytes)return false;
                foreach(var victim in victims){_entries.Remove(victim);_bytes-=victim.ByteCount;}
                _entries.Insert(0,new(formats,kind,text,bytes,fingerprint,sensitive,_security.SensitiveHistorySeconds,snapshot.SourcePath));_bytes+=bytes;changed=true;
            }
        }
        if(changed)Changed?.Invoke();return true;
    }
    // Called only after the clipboard confirms an explicit copy, never on paste or edit.
    public void RecordCopy(HistoryEntry entry)
    {
        lock(_gate)
        {
            if(_disposed || !_entries.Contains(entry))return;
            Promote(entry);
        }
        Changed?.Invoke();
    }

    private void Promote(HistoryEntry entry)
    {
        entry.LastSeenUtc=DateTimeOffset.UtcNow;
        if(ReferenceEquals(_entries[0],entry))return;
        _entries.Remove(entry);
        _entries.Insert(0,entry);
    }

    /// <summary>Explicit pinned note: one atomic change, no Clipboard, capture source or automatic eviction.</summary>
    public TextEditResult CreatePinnedNote(string text,Guid? collectionId,out Guid id)
    {
        id=Guid.Empty;
        if(string.IsNullOrWhiteSpace(text)||text.Length>MaximumItemBytes/2-1||text.Contains('\0'))return TextEditResult.InvalidText;
        byte[] payload;bool sensitive;var security=_security;
        try
        {
            payload=new UnicodeEncoding(false,false,true).GetBytes(text+"\0");
            sensitive=security.SensitiveMode!=SensitiveHistoryMode.Ordinary&&(SecretClassifier.IsSecret(text)||security.DetectPotentialPasswords&&PotentialPasswordClassifier.IsPotentialPassword(text));
        }
        catch(EncoderFallbackException){return TextEditResult.InvalidText;}
        catch(System.Text.RegularExpressions.RegexMatchTimeoutException){return TextEditResult.SensitiveBlocked;}
        var formats=new Dictionary<string,byte[]>(StringComparer.Ordinal){{"UnicodeText",payload}};var fingerprint=Fingerprint(formats);
        lock(_gate)
        {
            if(_disposed)return TextEditResult.NotFound;
            if(!ReferenceEquals(security,_security))return TextEditResult.Conflict;
            if(collectionId is {} group&&!_collections.Any(x=>x.Id==group))return TextEditResult.NotFound;
            if(_entries.Any(x=>x.Fingerprint==fingerprint&&Equal(x.StoredFormats,formats)))return TextEditResult.Duplicate;
            if(_entries.Count>=MaximumEntries||_bytes+payload.LongLength>MaximumBytes)return TextEditResult.CapacityExceeded;
            var note=new HistoryEntry(formats,"Text",text,payload.LongLength,fingerprint,sensitive,security.SensitiveHistorySeconds){IsPinned=true};
            if(collectionId is {} target)note.SetCollection(target,true);
            _entries.Insert(0,note);_bytes+=note.ByteCount;id=note.Id;
        }
        Changed?.Invoke();return TextEditResult.Success;
    }
    /// <summary>Edits one snapshot as plain text without touching Clipboard or evicting other entries.</summary>
    public TextEditResult EditText(HistoryEntry original,string text)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(text);
        if(original.Kind is not ("Text" or "Url" or "RichText"))return TextEditResult.Unsupported;
        if(string.IsNullOrWhiteSpace(text)||text.Length>MaximumItemBytes/2-1||text.Contains('\0'))return TextEditResult.InvalidText;
        var security=_security;
        bool sensitive;
        byte[] payload;
        try{
            payload=new UnicodeEncoding(false,false,true).GetBytes(text+"\0");
            sensitive=security.SensitiveMode!=SensitiveHistoryMode.Ordinary &&
                (original.IsSensitive||SecretClassifier.IsSecret(text)||
                security.DetectPotentialPasswords&&PotentialPasswordClassifier.IsPotentialPassword(text));
        }
        catch(EncoderFallbackException){return TextEditResult.InvalidText;}
        catch(System.Text.RegularExpressions.RegexMatchTimeoutException){return TextEditResult.SensitiveBlocked;}
        if(sensitive&&security.SensitiveMode==SensitiveHistoryMode.Skip&&!original.IsProtected)return TextEditResult.SensitiveBlocked;
        var formats=new Dictionary<string,byte[]>(StringComparer.Ordinal){{"UnicodeText",payload}};
        string fingerprint=Fingerprint(formats);
        string kind=IsWebLink(text)?"Url":"Text";
        PurgeExpired();
        lock(_gate){
            if(_disposed)return TextEditResult.NotFound;
            int index=_entries.FindIndex(x=>x.Id==original.Id);
            if(index<0)return TextEditResult.NotFound;
            if(!ReferenceEquals(_entries[index],original)||!ReferenceEquals(security,_security))return TextEditResult.Conflict;
            if(sensitive&&security.SensitiveMode==SensitiveHistoryMode.Skip&&!original.IsProtected)return TextEditResult.SensitiveBlocked;
            if(security.SensitiveMode==SensitiveHistoryMode.Temporary&&original.IsSensitive&&!original.IsProtected&&(original.ExpiresAtUtc<=DateTimeOffset.UtcNow||
                original.ExpiryTimestamp<=System.Diagnostics.Stopwatch.GetTimestamp()))return TextEditResult.NotFound;
            if(Equal(original.StoredFormats,formats))return TextEditResult.Success;
            if(_entries.Any(x=>x.Id!=original.Id&&x.Fingerprint==fingerprint&&Equal(x.StoredFormats,formats)))return TextEditResult.Duplicate;
            if(_bytes-original.ByteCount+payload.LongLength>MaximumBytes)return TextEditResult.CapacityExceeded;
            _entries[index]=new(original,formats,kind,text,payload.LongLength,fingerprint,sensitive,security.SensitiveHistorySeconds);
            _bytes=_bytes-original.ByteCount+payload.LongLength;
        }
        Changed?.Invoke();
        return TextEditResult.Success;
    }
    public void Remove(Guid id)
    {
        bool changed=false;
        lock(_gate){var item=_entries.FirstOrDefault(x=>x.Id==id);if(item is not null&&!item.IsPinned){_entries.Remove(item);_bytes-=item.ByteCount;changed=true;}}
        if(changed)Changed?.Invoke();
    }
    /// <summary>Explicit Library action: one notification for a stable snapshot of IDs.</summary>
    public int RemoveMany(IEnumerable<Guid> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var selected=ids.ToHashSet();
        int removed;
        lock(_gate){
            if(_disposed)return 0;
            removed=_entries.RemoveAll(x=>selected.Contains(x.Id)&&!x.IsPinned);
            if(removed>0)_bytes=_entries.Sum(x=>x.ByteCount);
        }
        if(removed>0)Changed?.Invoke();
        return removed;
    }
    public void SetPinned(IEnumerable<Guid> ids,bool pinned)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var selected=ids.ToHashSet();
        bool changed=false;
        lock(_gate){
            if(_disposed)return;
            foreach(var entry in _entries.Where(x=>selected.Contains(x.Id)&&x.IsPinned!=pinned)){
                entry.IsPinned=pinned;changed=true;
            }
        }
        if(changed)Changed?.Invoke();
    }
    public void TogglePin(Guid id)
    {
        bool changed=false;
        lock(_gate){var item=_entries.FirstOrDefault(x=>x.Id==id);if(item is not null){item.IsPinned=!item.IsPinned;changed=true;}}
        if(changed)Changed?.Invoke();
    }
    public void Clear(bool includePinned=false)
    {
        bool changed;
        lock(_gate){changed=_entries.RemoveAll(x=>!x.IsPinned&&(includePinned||!x.IsProtected))>0;_bytes=_entries.Sum(x=>x.ByteCount);}
        if(changed)Changed?.Invoke();
    }
    public void Dispose()
    {
        bool changed;
        lock(_gate){changed=_entries.Count>0||_collections.Count>0;_disposed=true;_entries.Clear();_collections.Clear();_bytes=0;}
        if(changed)Changed?.Invoke();Changed=null;
    }
    private static string Fingerprint(IReadOnlyDictionary<string,byte[]> formats)
    {
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach(var pair in formats.OrderBy(x=>x.Key,StringComparer.Ordinal)){
            var name=Encoding.UTF8.GetBytes(pair.Key);
            hash.AppendData(BitConverter.GetBytes(name.Length));hash.AppendData(name);
            hash.AppendData(BitConverter.GetBytes(pair.Value.Length));hash.AppendData(pair.Value);
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }
    private static bool IsSensitive(HistoryEntry entry,bool detectPotentialPasswords)
    {
        try{
            var texts=new List<string>{entry.Text};
            if(entry.StoredFormats.TryGetValue("UnicodeText",out var unicode))texts.Add(TextPayloadReader.Unicode(unicode));
            if(entry.StoredFormats.TryGetValue("HTML Format",out var html)){
                texts.Add(TextPayloadReader.Html(html));
                if(SecretClassifier.IsSecret(Encoding.UTF8.GetString(html)))return true;
            }
            if(entry.StoredFormats.TryGetValue("Rich Text Format",out var rtf)){
                texts.Add(TextPayloadReader.Rtf(rtf));
                if(SecretClassifier.IsSecret(Encoding.Latin1.GetString(rtf)))return true;
            }
            return texts.Any(SecretClassifier.IsSecret)||detectPotentialPasswords&&texts.Any(PotentialPasswordClassifier.IsPotentialPassword);
        }
        // Fail closed if a payload cannot be reclassified under the new policy.
        catch(Exception ex)when(ex is FormatException or ArgumentException or InvalidOperationException or OverflowException or System.Text.RegularExpressions.RegexMatchTimeoutException){return true;}
    }
    private static bool IsWebLink(string text)
    {
        text=text.Trim();
        if(text.Length==0||text.Any(char.IsWhiteSpace))return false;
        if(Uri.TryCreate(text,UriKind.Absolute,out var absolute)&&absolute.Scheme is "http" or "https"&&absolute.Host.Length>0)return true;
        // Classify common browser-style www links without changing their copied bytes or making a network request.
        return text.StartsWith("www.",StringComparison.OrdinalIgnoreCase)&&!text.Contains('@')&&
            Uri.TryCreate("https://"+text,UriKind.Absolute,out var bare)&&bare.HostNameType==UriHostNameType.Dns&&
            bare.UserInfo.Length==0&&bare.Host.StartsWith("www.",StringComparison.OrdinalIgnoreCase)&&bare.Host[4..].Contains('.');
    }
    private static bool Equal(IReadOnlyDictionary<string,byte[]> left,IReadOnlyDictionary<string,byte[]> right)=>
        left.Count==right.Count && left.All(x=>right.TryGetValue(x.Key,out var bytes)&&x.Value.AsSpan().SequenceEqual(bytes));
}


