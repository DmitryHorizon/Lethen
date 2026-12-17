using Lethen.Core;
using Microsoft.Data.Sqlite;
using System.Security.Cryptography;

namespace Lethen.Storage;

public sealed partial class SQLiteHistoryStore
{
    // Keep only immutable metadata and content hashes, never a second payload copy
    // or references to arrays supplied by Save callers.
    private sealed record PayloadStamp(int Length,string Sha256);
    private sealed record EntryStamp(int Position,DateTimeOffset CreatedUtc,bool Pinned,string? Source,
        bool Sensitive,DateTimeOffset? Expires,Dictionary<string,PayloadStamp> Formats,HashSet<Guid> Collections);
    private sealed record SnapshotIndex(HistoryCollection[] Collections,Dictionary<Guid,EntryStamp> Entries,Guid? Boot,int? Sequence,long? StartupEvent);
    private SnapshotIndex? _index;
    private int _loadedSchema;

    private static SnapshotIndex Index(HistoryArchive archive)
    {
        var entries=new Dictionary<Guid,EntryStamp>();
        for(int position=0;position<archive.Entries.Count;position++)
        {
            var record=archive.Entries[position];
            entries.Add(record.Id,new(position,record.CreatedUtc,record.IsPinned,record.SourcePath,record.IsSensitive,record.ExpiresAtUtc,
                record.Formats.ToDictionary(x=>x.Key,x=>new PayloadStamp(x.Value.Length,Convert.ToHexString(SHA256.HashData(x.Value))),StringComparer.Ordinal),record.CollectionIds.ToHashSet()));
        }
        return new(archive.Collections.ToArray(),entries,archive.BootSessionId,archive.BootSequence,archive.StartupEventId);
    }
    private static bool MetadataEqual(EntryStamp a,EntryStamp b)=>a.Position==b.Position&&a.CreatedUtc==b.CreatedUtc&&a.Pinned==b.Pinned&&
        a.Source==b.Source&&a.Sensitive==b.Sensitive&&a.Expires==b.Expires;
    private static bool Equal(SnapshotIndex a,SnapshotIndex b)=>a.Boot==b.Boot&&a.Sequence==b.Sequence&&a.StartupEvent==b.StartupEvent&&a.Collections.SequenceEqual(b.Collections)&&a.Entries.Count==b.Entries.Count&&
        a.Entries.All(x=>b.Entries.TryGetValue(x.Key,out var other)&&MetadataEqual(x.Value,other)&&x.Value.Collections.SetEquals(other.Collections)&&
            x.Value.Formats.Count==other.Formats.Count&&x.Value.Formats.All(f=>other.Formats.TryGetValue(f.Key,out var stamp)&&f.Value==stamp));

    private void ApplyDelta(SqliteConnection db,SqliteTransaction transaction,HistoryArchive archive,SnapshotIndex next)
    {
        var previous=_index??new SnapshotIndex([],[],null,null,null);
        var commands=new Dictionary<string,SqliteCommand>(StringComparer.Ordinal);
        void Write(string sql,params (string Name,object? Value)[] values)
        {
            if(!commands.TryGetValue(sql,out var command))
            {
                command=Command(db,transaction,sql,values);commands.Add(sql,command);command.Prepare();
            }
            else foreach(var pair in values)command.Parameters[pair.Name].Value=pair.Value??DBNull.Value;
            command.ExecuteNonQuery();
        }
        try
        {
            if(previous.Boot!=next.Boot||previous.Sequence!=next.Sequence||previous.StartupEvent!=next.StartupEvent)
                Write("UPDATE session_state SET boot_id=$boot,boot_sequence=$sequence,startup_event=$event WHERE id=1;",
                    ("$boot",next.Boot?.ToString("D")),("$sequence",next.Sequence),("$event",next.StartupEvent));
            foreach(var id in previous.Entries.Keys.Except(next.Entries.Keys))Write("DELETE FROM entries WHERE id=$id;",("$id",id.ToString("D")));
            var oldCollections=previous.Collections.ToDictionary(x=>x.Id);
            var newCollectionIds=next.Collections.Select(x=>x.Id).ToHashSet();
            foreach(var id in oldCollections.Keys.Except(newCollectionIds))Write("DELETE FROM collections WHERE id=$id;",("$id",id.ToString("D")));

            // Collection order has always been stored as positive rowid. Two phases
            // avoid rowid collisions during swaps; no entry or payload is recreated.
            bool collectionOrderChanged=!previous.Collections.Select(x=>x.Id).SequenceEqual(next.Collections.Select(x=>x.Id));
            if(collectionOrderChanged)Write("UPDATE collections SET rowid=-rowid;");
            for(int position=0;position<next.Collections.Length;position++)
            {
                var collection=next.Collections[position];string id=collection.Id.ToString("D");
                if(!oldCollections.TryGetValue(collection.Id,out var old))
                    Write("INSERT INTO collections(rowid,id,name,icon) VALUES($position,$id,$name,$icon);",("$position",position+1),("$id",id),("$name",collection.Name),("$icon",collection.Icon));
                else if(collectionOrderChanged)
                    Write("UPDATE collections SET rowid=$position,name=$name,icon=$icon WHERE id=$id;",("$position",position+1),("$id",id),("$name",collection.Name),("$icon",collection.Icon));
                else if(collection!=old)
                    Write("UPDATE collections SET name=$name,icon=$icon WHERE id=$id;",("$id",id),("$name",collection.Name),("$icon",collection.Icon));
            }
            // positions are UNIQUE. Only moved rows enter the negative temporary
            // range before their final position is assigned in the same transaction.
            foreach(var pair in previous.Entries)
                if(next.Entries.TryGetValue(pair.Key,out var current)&&pair.Value.Position!=current.Position)
                    Write("UPDATE entries SET position=-position-1 WHERE id=$id;",("$id",pair.Key.ToString("D")));
            foreach(var record in archive.Entries)
            {
                string id=record.Id.ToString("D");var current=next.Entries[record.Id];previous.Entries.TryGetValue(record.Id,out var old);
                if(old is null)
                    Write("INSERT INTO entries(id,position,created_utc,pinned,source_path,sensitive,expires_utc) VALUES($id,$position,$created,$pinned,$source,$sensitive,$expires);",
                        ("$id",id),("$position",current.Position),("$created",record.CreatedUtc.UtcTicks),("$pinned",record.IsPinned?1:0),("$source",record.SourcePath),("$sensitive",record.IsSensitive?1:0),("$expires",record.ExpiresAtUtc?.UtcTicks));
                else if(!MetadataEqual(old,current))
                    Write("UPDATE entries SET position=$position,created_utc=$created,pinned=$pinned,source_path=$source,sensitive=$sensitive,expires_utc=$expires WHERE id=$id;",
                        ("$id",id),("$position",current.Position),("$created",record.CreatedUtc.UtcTicks),("$pinned",record.IsPinned?1:0),("$source",record.SourcePath),("$sensitive",record.IsSensitive?1:0),("$expires",record.ExpiresAtUtc?.UtcTicks));
                if(old is not null)
                {
                    foreach(var name in old.Formats.Keys.Except(current.Formats.Keys))Write("DELETE FROM formats WHERE entry_id=$id AND name=$name;",("$id",id),("$name",name));
                    foreach(var collection in old.Collections.Except(current.Collections))Write("DELETE FROM membership WHERE entry_id=$id AND collection_id=$collection;",("$id",id),("$collection",collection.ToString("D")));
                }
                foreach(var format in record.Formats)
                    if(old is null||!old.Formats.TryGetValue(format.Key,out var stamp)||stamp!=current.Formats[format.Key])
                        Write("INSERT INTO formats(entry_id,name,payload) VALUES($id,$name,$payload) ON CONFLICT(entry_id,name) DO UPDATE SET payload=excluded.payload;",("$id",id),("$name",format.Key),("$payload",format.Value));
                foreach(var collection in current.Collections)
                    if(old is null||!old.Collections.Contains(collection))Write("INSERT INTO membership(entry_id,collection_id) VALUES($id,$collection);",("$id",id),("$collection",collection.ToString("D")));
            }
        }
        finally{foreach(var command in commands.Values)command.Dispose();}
    }
}
