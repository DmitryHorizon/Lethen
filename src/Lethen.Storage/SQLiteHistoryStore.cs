using Lethen.Core;
using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
using System.Buffers.Binary;

namespace Lethen.Storage;

public sealed record HistoryArchiveLoadResult(HistoryArchive? Archive,string? Error);
public sealed record HistoryArchiveSaveResult(bool Success,string? Error);

/// <summary>Explicit opt-in snapshot storage beside the executable. Construction never touches disk.
/// No fallback directory, content diagnostics, implicit capture or file cleanup.</summary>
public sealed partial class SQLiteHistoryStore
{
    private const int ApplicationId=0x4C54484E;
    private const long MaximumDiskBytes=256L*1024*1024;
    private const long MinimumFreeBytes=100L*1024*1024;
    // DELETE journaling can temporarily need another database's worth of pages.
    // Leave headroom below the combined 256 MiB database + journal budget.
    private const int MaximumPages=24*1024;
    private const long MaximumDatabaseBytes=96L*1024*1024;
    private static readonly HashSet<string> AllowedFormats=new(StringComparer.Ordinal)
        {"UnicodeText","HTML Format","Rich Text Format","PNG","CF_DIB","CF_DIBV5","CF_HDROP"};
    private readonly object _gate=new();
    private readonly string _directory,_path;
    private string? _blocked;
    private bool _loaded;
    private string? _fingerprint;

    public SQLiteHistoryStore(string baseDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(baseDirectory);
        _directory=Path.GetFullPath(baseDirectory);
        _path=Path.Combine(_directory,"history.db");
    }

    public HistoryArchiveLoadResult Load()
    {
        lock(_gate)
        {
            if(_blocked is not null)return new(null,_blocked);
            try
            {
                _loaded=false;
                _fingerprint=Fingerprint();
                if(_fingerprint is null){_loaded=true;_index=null;_loadedSchema=0;return new(null,null);}
                CheckDiskBudget();
                HistoryArchive archive;
                try{archive=ReadValidated();}
                catch(SqliteException ex)when(ex.SqliteExtendedErrorCode==776) // SQLITE_READONLY_ROLLBACK
                {
                    RecoverOwnJournal();
                    _fingerprint=Fingerprint();
                    archive=ReadValidated();
                }
                if(Fingerprint()!=_fingerprint)return BlockLoad("HistoryStorageChanged");
                _index=Index(archive);_loaded=true;
                return new(archive,null);
            }
            catch(UnsupportedSchemaException){return BlockLoad("HistoryStorageNewer");}
            catch(InvalidDataException){return BlockLoad("HistoryStorageInvalid");}
            catch(ArgumentOutOfRangeException){return BlockLoad("HistoryStorageInvalid");}
            catch(StorageCapacityException){return new(null,"HistoryStorageCapacity");}
            catch(Exception ex)when(IsStorageError(ex)){return new(null,ErrorCode(ex));}
        }
    }

    private HistoryArchive ReadValidated()
    {
        using var db=Open(SqliteOpenMode.ReadOnly);
        using var transaction=db.BeginTransaction(deferred:true);
        int schema=ValidateDatabase(db,transaction);
        var archive=ReadArchive(db,transaction,schema);_loadedSchema=schema;
        transaction.Commit();return archive;
    }

    private void RecoverOwnJournal()
    {
        // SQLite cannot roll back a hot journal through a read-only connection.
        // Before allowing its native recovery write, inspect only bounded headers
        // to identify our own supported file format. Never replay/delete a journal
        // ourselves. See sqlite.org/lockingv3.html and sqlite.org/fileformat.html.
        CheckDiskBudget();
        Span<byte> header=stackalloc byte[100];
        using(var file=new FileStream(_path,FileMode.Open,FileAccess.Read,FileShare.Read))
        {
            if(file.Length<4096||file.Length>MaximumDatabaseBytes||file.Length%4096!=0)throw new InvalidDataException();
            file.ReadExactly(header);
        }
        if(!header[..16].SequenceEqual("SQLite format 3\0"u8)||BinaryPrimitives.ReadUInt16BigEndian(header[16..18])!=4096||
           header[18]!=1||header[19]!=1||header[20]!=0||header[21]!=64||header[22]!=32||header[23]!=32||
           BinaryPrimitives.ReadUInt32BigEndian(header[68..72])!=ApplicationId)throw new InvalidDataException();
        uint version=BinaryPrimitives.ReadUInt32BigEndian(header[60..64]);
        if(version>HistoryArchive.CurrentSchemaVersion)throw new UnsupportedSchemaException();
        if(version is <1 or >HistoryArchive.CurrentSchemaVersion)throw new InvalidDataException();
        Span<byte> journal=stackalloc byte[28];
        using(var file=new FileStream(_path+"-journal",FileMode.Open,FileAccess.Read,FileShare.Read))
        {
            if(file.Length<=512||file.Length>MaximumDiskBytes-MaximumDatabaseBytes)throw new InvalidDataException();
            file.ReadExactly(journal);
        }
        uint sector=BinaryPrimitives.ReadUInt32BigEndian(journal[20..24]);
        uint originalPages=BinaryPrimitives.ReadUInt32BigEndian(journal[16..20]);
        if(!journal[..8].SequenceEqual(new byte[]{0xD9,0xD5,0x05,0xF9,0x20,0xA1,0x63,0xD7})||
           BinaryPrimitives.ReadUInt32BigEndian(journal[24..28])!=4096||sector is <512 or >65536||
           (sector&(sector-1))!=0||originalPages==0||originalPages>MaximumPages)throw new InvalidDataException();
        using var db=Open(SqliteOpenMode.ReadWrite); // Never CREATE or initialize an unknown file.
        using var transaction=db.BeginTransaction(deferred:true);
        ValidateDatabase(db,transaction); // SQLite performs recovery before reading schema/pages.
        transaction.Commit();
    }

    public HistoryArchiveSaveResult Save(HistoryArchive archive)
    {
        lock(_gate)
        {
            if(_blocked is not null)return new(false,_blocked);
            if(!_loaded)return new(false,"HistoryStorageLoadRequired");
            try
            {
                ValidateArchive(archive);
                CheckDiskBudget();
                if(Fingerprint()!=_fingerprint){_blocked="HistoryStorageChanged";return new(false,_blocked);}
                var next=Index(archive);
                if(_fingerprint is not null&&_loadedSchema==HistoryArchive.CurrentSchemaVersion&&_index is not null&&Equal(_index,next))return new(true,null);
                var drive=new DriveInfo(Path.GetPathRoot(_directory)!);
                // Reserve 100 MiB plus our maximum database growth and rollback
                // journal. Concurrent external disk writers remain outside this preflight.
                if(drive.AvailableFreeSpace<MinimumFreeBytes+2*MaximumDatabaseBytes)
                    throw new StorageCapacityException();
                bool existed=_fingerprint is not null;
                // Exclusive creation prevents a competing file from being silently initialized.
                if(!existed){using var file=new FileStream(_path,FileMode.CreateNew,FileAccess.Write,FileShare.None);}
                using var db=Open(SqliteOpenMode.ReadWrite);
                // Do not change journaling or any database bytes before checking an existing schema.
                if(existed)ValidateDatabase(db,null);
                Execute(db,null,"PRAGMA foreign_keys=ON; PRAGMA journal_mode=DELETE; PRAGMA synchronous=FULL; PRAGMA secure_delete=ON;");
                if(!existed)Execute(db,null,"PRAGMA page_size=4096;");
                long pageSize=Scalar(db,null,"PRAGMA page_size;");
                if(pageSize!=4096)throw new InvalidDataException();
                Execute(db,null,$"PRAGMA max_page_count={MaximumPages};");
                using var transaction=db.BeginTransaction(deferred:false);
                if(existed&&Fingerprint()!=_fingerprint){_blocked="HistoryStorageChanged";return new(false,_blocked);}
                if(!existed)CreateSchema(db,transaction);
                // Validate live schema under the write transaction before replacing our snapshot.
                int schema=ValidateDatabase(db,transaction);
                if(schema==1)
                {
                    // Metadata migration and the replacement snapshot commit or
                    // roll back together. Merely loading schema 1 never migrates it.
                    Execute(db,transaction,"ALTER TABLE entries ADD COLUMN sensitive INTEGER NOT NULL DEFAULT 0 CHECK(sensitive IN(0,1)); ALTER TABLE entries ADD COLUMN expires_utc INTEGER; PRAGMA user_version=2;");
                    ValidateDatabase(db,transaction);schema=2;
                }
                if(schema==2)
                {
                    Execute(db,transaction,"ALTER TABLE collections ADD COLUMN icon TEXT NOT NULL DEFAULT 'folder'; PRAGMA user_version=3;");
                    ValidateDatabase(db,transaction);schema=3;
                }
                if(schema==3)
                {
                    Execute(db,transaction,"CREATE TABLE session_state(id INTEGER PRIMARY KEY NOT NULL CHECK(id=1),boot_id TEXT); INSERT INTO session_state(id,boot_id) VALUES(1,NULL); PRAGMA user_version=4;");
                    ValidateDatabase(db,transaction);
                }
                if(schema<=4)
                {
                    Execute(db,transaction,"ALTER TABLE session_state ADD COLUMN boot_sequence INTEGER; PRAGMA user_version=5;");
                    ValidateDatabase(db,transaction);
                }
                if(schema<=5)
                {
                    Execute(db,transaction,"ALTER TABLE session_state ADD COLUMN startup_event INTEGER; PRAGMA user_version=6;");
                    ValidateDatabase(db,transaction);
                }
                ApplyDelta(db,transaction,archive,next);
                transaction.Commit();
                _fingerprint=Fingerprint();_index=next;_loadedSchema=HistoryArchive.CurrentSchemaVersion;
                return new(true,null);
            }
            catch(UnsupportedSchemaException){_blocked="HistoryStorageNewer";return new(false,_blocked);}
            catch(InvalidDataException){return new(false,"HistoryStorageInvalid");}
            catch(StorageCapacityException){return new(false,"HistoryStorageCapacity");}
            catch(Exception ex)when(IsStorageError(ex)){return new(false,ErrorCode(ex));}
        }
    }

    private SqliteConnection Open(SqliteOpenMode mode)
    {
        var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=_path,Mode=mode,Cache=SqliteCacheMode.Private,Pooling=false,DefaultTimeout=2}.ToString());
        try{db.Open();Execute(db,null,"PRAGMA temp_store=MEMORY;");return db;}catch{db.Dispose();throw;}
    }
    private static void CreateSchema(SqliteConnection db,SqliteTransaction transaction)=>Execute(db,transaction,$"""
        CREATE TABLE collections(id TEXT PRIMARY KEY NOT NULL,name TEXT NOT NULL,icon TEXT NOT NULL DEFAULT 'folder');
        CREATE TABLE session_state(id INTEGER PRIMARY KEY NOT NULL CHECK(id=1),boot_id TEXT,boot_sequence INTEGER,startup_event INTEGER);
        INSERT INTO session_state(id,boot_id) VALUES(1,NULL);
        CREATE TABLE entries(id TEXT PRIMARY KEY NOT NULL,position INTEGER NOT NULL UNIQUE,created_utc INTEGER NOT NULL,pinned INTEGER NOT NULL CHECK(pinned IN(0,1)),source_path TEXT,sensitive INTEGER NOT NULL DEFAULT 0 CHECK(sensitive IN(0,1)),expires_utc INTEGER);
        CREATE TABLE formats(entry_id TEXT NOT NULL REFERENCES entries(id) ON DELETE CASCADE,name TEXT NOT NULL,payload BLOB NOT NULL,PRIMARY KEY(entry_id,name));
        CREATE TABLE membership(entry_id TEXT NOT NULL REFERENCES entries(id) ON DELETE CASCADE,collection_id TEXT NOT NULL REFERENCES collections(id) ON DELETE CASCADE,PRIMARY KEY(entry_id,collection_id));
        PRAGMA application_id={ApplicationId}; PRAGMA user_version={HistoryArchive.CurrentSchemaVersion};
        """);

    private static int ValidateDatabase(SqliteConnection db,SqliteTransaction? transaction)
    {
        long version=Scalar(db,transaction,"PRAGMA user_version;");
        if(version>HistoryArchive.CurrentSchemaVersion)throw new UnsupportedSchemaException();
        if(version is <1 or >HistoryArchive.CurrentSchemaVersion||Scalar(db,transaction,"PRAGMA application_id;")!=ApplicationId)throw new InvalidDataException();
        if(Scalar(db,transaction,"PRAGMA page_size;")!=4096)throw new InvalidDataException();
        using(var command=Command(db,transaction,"PRAGMA quick_check;"))
        using(var reader=command.ExecuteReader())
        {if(!reader.Read()||reader.GetString(0)!="ok"||reader.Read())throw new InvalidDataException();}
        using(var command=Command(db,transaction,"PRAGMA foreign_key_check;"))
        using(var reader=command.ExecuteReader()){if(reader.Read())throw new InvalidDataException();}
        // Reject extra objects, including triggers/views that could alter snapshot writes.
        using(var command=Command(db,transaction,"SELECT type,name FROM sqlite_master WHERE name NOT GLOB 'sqlite_*';"))
        using(var reader=command.ExecuteReader())
        {
            var names=new HashSet<string>(StringComparer.Ordinal);
            while(reader.Read())
                if(reader.GetString(0)!="table"||!names.Add(reader.GetString(1)))throw new InvalidDataException();
            if(!names.SetEquals(version>=4?["entries","formats","collections","membership","session_state"]:["entries","formats","collections","membership"]))throw new InvalidDataException();
        }
        if(version>=4&&(Scalar(db,transaction,"SELECT count(*) FROM session_state;")!=1||Scalar(db,transaction,"SELECT count(*) FROM session_state WHERE typeof(id)!='integer' OR id!=1 OR (boot_id IS NOT NULL AND (typeof(boot_id)!='text' OR length(CAST(boot_id AS BLOB))!=36));")!=0))throw new InvalidDataException();
        if(version>=5 && Scalar(db,transaction,"SELECT count(*) FROM session_state WHERE boot_sequence IS NOT NULL AND (boot_id IS NULL OR typeof(boot_sequence)!='integer' OR boot_sequence NOT BETWEEN -2147483648 AND 2147483647);")!=0)throw new InvalidDataException();
        string entryColumns="id,position,created_utc,pinned,source_path"+(version>=2?",sensitive,expires_utc":"");
        if(version>=6 && Scalar(db,transaction,"SELECT count(*) FROM session_state WHERE startup_event IS NOT NULL AND (boot_id IS NULL OR typeof(startup_event)!='integer' OR startup_event<=0);")!=0)throw new InvalidDataException();
        var sessionColumns="id,boot_id"+(version>=5?",boot_sequence":"")+(version>=6?",startup_event":"");
        foreach(var pair in new[]{("entries",entryColumns),("formats","entry_id,name,payload"),("collections",version>=3?"id,name,icon":"id,name"),("membership","entry_id,collection_id")}.Concat(version>=4?new[]{("session_state",sessionColumns)}:Array.Empty<(string,string)>()))
        {
            using var command=Command(db,transaction,$"PRAGMA table_info({pair.Item1});");
            using var reader=command.ExecuteReader();var names=new List<string>();
            while(reader.Read())names.Add(reader.GetString(1));
            if(string.Join(',',names)!=pair.Item2)throw new InvalidDataException();
        }
        if(Scalar(db,transaction,"SELECT count(*) FROM collections WHERE rowid<=0;")!=0)throw new InvalidDataException();
        if(Scalar(db,transaction,"SELECT count(*) FROM entries;")>MemoryHistoryStore.MaximumEntries||Scalar(db,transaction,"SELECT count(*) FROM collections;")>HistoryArchive.MaximumCollections)
            throw new InvalidDataException();
        // SQLite text length stops at NUL. Bound encoded bytes too, before fetching
        // values, so an untrusted database cannot hide a large suffix after NUL.
        if(Scalar(db,transaction,"SELECT count(*) FROM collections WHERE length(CAST(name AS BLOB))>256 OR length(CAST(id AS BLOB))!=36;")!=0||
           Scalar(db,transaction,"SELECT count(*) FROM entries WHERE length(CAST(id AS BLOB))!=36 OR length(CAST(source_path AS BLOB))>131072;")!=0||
           Scalar(db,transaction,"SELECT count(*) FROM formats WHERE length(CAST(entry_id AS BLOB))!=36 OR length(CAST(name AS BLOB))>32;")!=0||
           Scalar(db,transaction,"SELECT count(*) FROM membership WHERE length(CAST(entry_id AS BLOB))!=36 OR length(CAST(collection_id AS BLOB))!=36;")!=0)
            throw new InvalidDataException();
        // Validate bounded values using SQLite length() before materializing any payload/text.
        if(Scalar(db,transaction,"SELECT count(*) FROM collections WHERE typeof(name)!='text' OR typeof(id)!='text' OR length(name)>64 OR length(name)<1 OR length(id)!=36;")!=0||
           Scalar(db,transaction,"SELECT count(*) FROM entries WHERE typeof(id)!='text' OR typeof(position)!='integer' OR typeof(created_utc)!='integer' OR typeof(pinned)!='integer' OR (source_path IS NOT NULL AND typeof(source_path)!='text') OR length(id)!=36 OR length(source_path)>32768;")!=0||
           Scalar(db,transaction,"SELECT count(*) FROM formats WHERE typeof(entry_id)!='text' OR typeof(name)!='text' OR typeof(payload)!='blob' OR length(entry_id)!=36 OR length(payload)<1 OR length(payload)>8388608 OR length(name)>32;")!=0||
           Scalar(db,transaction,"SELECT count(*) FROM membership WHERE typeof(entry_id)!='text' OR typeof(collection_id)!='text' OR length(entry_id)!=36 OR length(collection_id)!=36;")!=0||
           Scalar(db,transaction,"SELECT count(*) FROM formats;")>MemoryHistoryStore.MaximumEntries*AllowedFormats.Count||
           Scalar(db,transaction,"SELECT count(*) FROM membership;")>MemoryHistoryStore.MaximumEntries*HistoryArchive.MaximumCollections||
           Scalar(db,transaction,"SELECT coalesce(sum(length(payload)),0) FROM formats;")>MemoryHistoryStore.MaximumBytes)
            throw new InvalidDataException();
        if(version>=2&&Scalar(db,transaction,"SELECT count(*) FROM entries WHERE typeof(sensitive)!='integer' OR sensitive NOT IN(0,1) OR (expires_utc IS NOT NULL AND typeof(expires_utc)!='integer') OR (sensitive=1 AND ((pinned!=1 AND NOT EXISTS(SELECT 1 FROM membership m WHERE m.entry_id=entries.id)) OR expires_utc IS NULL OR expires_utc<=created_utc)) OR (sensitive=0 AND expires_utc IS NOT NULL);")!=0)
            throw new InvalidDataException();
        if(version>=3&&Scalar(db,transaction,"SELECT count(*) FROM collections WHERE typeof(icon)!='text' OR length(CAST(icon AS BLOB))>80 OR length(icon)<1 OR length(icon)>80;")!=0)
            throw new InvalidDataException();
        return (int)version;
    }

    private static HistoryArchive ReadArchive(SqliteConnection db,SqliteTransaction transaction,int schema)
    {
        var collections=new List<HistoryCollection>();
        using(var command=Command(db,transaction,schema>=3?"SELECT id,name,icon FROM collections ORDER BY rowid;":"SELECT id,name,'folder' FROM collections ORDER BY rowid;"))
        using(var reader=command.ExecuteReader())
            while(reader.Read())collections.Add(new(ParseId(reader.GetString(0)),reader.GetString(1),reader.GetString(2)));
        var entries=new List<HistoryRecord>();
        string sensitiveColumns=schema>=2?"sensitive,expires_utc":"0 AS sensitive,NULL AS expires_utc";
        using(var command=Command(db,transaction,$"SELECT id,position,created_utc,pinned,source_path,{sensitiveColumns} FROM entries ORDER BY position;"))
        using(var reader=command.ExecuteReader())
        {
            while(reader.Read())
            {
                if(reader.GetInt64(1)!=entries.Count||reader.GetInt64(3) is not (0 or 1))throw new InvalidDataException();
                string id=reader.GetString(0);var formats=new Dictionary<string,byte[]>(StringComparer.Ordinal);var memberships=new List<Guid>();
                using(var values=Command(db,transaction,"SELECT name,payload FROM formats WHERE entry_id=$id;",("$id",id)))
                using(var valueReader=values.ExecuteReader())
                    while(valueReader.Read())formats.Add(valueReader.GetString(0),valueReader.GetFieldValue<byte[]>(1));
                using(var values=Command(db,transaction,"SELECT collection_id FROM membership WHERE entry_id=$id;",("$id",id)))
                using(var valueReader=values.ExecuteReader())
                    while(valueReader.Read())memberships.Add(ParseId(valueReader.GetString(0)));
                entries.Add(new(ParseId(id),new DateTimeOffset(reader.GetInt64(2),TimeSpan.Zero),reader.GetInt64(3)==1,reader.IsDBNull(4)?null:reader.GetString(4),formats,memberships,
                    reader.GetInt64(5)==1,reader.IsDBNull(6)?null:new DateTimeOffset(reader.GetInt64(6),TimeSpan.Zero)));
            }
        }
        Guid? boot=null;
        if(schema>=4){using var command=Command(db,transaction,"SELECT boot_id FROM session_state WHERE id=1;");if(command.ExecuteScalar() is string value)boot=ParseId(value);}
        int? sequence=null;
        if(schema>=5)
        {
            using var query=Command(db,transaction,"SELECT boot_sequence FROM session_state WHERE id=1;");
            if(query.ExecuteScalar() is long counter)sequence=checked((int)counter);
        }
        long? startupEvent=null;
        if(schema>=6)
        {
            using var query=Command(db,transaction,"SELECT startup_event FROM session_state WHERE id=1;");
            if(query.ExecuteScalar() is long value)startupEvent=value;
        }
        var archive=new HistoryArchive(HistoryArchive.CurrentSchemaVersion,collections,entries){BootSessionId=boot,BootSequence=sequence,StartupEventId=startupEvent};
        ValidateArchive(archive);return archive;
    }

    internal static void ValidateArchive(HistoryArchive archive)
    {
        if(archive is null||archive.BootSessionId==Guid.Empty||((archive.BootSequence.HasValue||archive.StartupEventId.HasValue)&&!archive.BootSessionId.HasValue)||archive.StartupEventId is <=0||archive.SchemaVersion!=HistoryArchive.CurrentSchemaVersion||archive.Collections is null||archive.Entries is null||
           archive.Collections.Count>HistoryArchive.MaximumCollections||archive.Entries.Count>MemoryHistoryStore.MaximumEntries)throw new InvalidDataException();
        var collections=new HashSet<Guid>();var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var collection in archive.Collections)
            if(collection is null||collection.Id==Guid.Empty||!collections.Add(collection.Id)||string.IsNullOrWhiteSpace(collection.Name)||collection.Name.Length>64||collection.Name!=collection.Name.Trim()||collection.Name.Contains('\0')||!CollectionIcon.IsValid(collection.Icon)||!names.Add(collection.Name))throw new InvalidDataException();
        var ids=new HashSet<Guid>();long total=0;
        foreach(var entry in archive.Entries)
        {
            if(entry is null||entry.Id==Guid.Empty||!ids.Add(entry.Id)||entry.Formats is null||entry.Formats.Count is <1 or >7||entry.CollectionIds is null||
               entry.CollectionIds.Count>HistoryArchive.MaximumCollections||entry.CollectionIds.Distinct().Count()!=entry.CollectionIds.Count||entry.CollectionIds.Any(id=>!collections.Contains(id))||
               entry.SourcePath is {Length:>32768}||entry.SourcePath?.Contains('\0')==true)throw new InvalidDataException();
            if(entry.IsSensitive?(!entry.IsPinned&&entry.CollectionIds.Count==0||entry.ExpiresAtUtc is not {} expiry||expiry<=entry.CreatedUtc):entry.ExpiresAtUtc is not null)
                throw new InvalidDataException();
            long item=0;
            foreach(var format in entry.Formats)
            {
                if(!AllowedFormats.Contains(format.Key)||format.Value is null||format.Value.Length==0)throw new InvalidDataException();
                item+=format.Value.LongLength;if(item>MemoryHistoryStore.MaximumItemBytes)throw new InvalidDataException();
            }
            total+=item;if(total>MemoryHistoryStore.MaximumBytes)throw new InvalidDataException();
        }
    }

    private void CheckDiskBudget()
    {
        long total=0;
        foreach(string suffix in new[]{"","-journal","-wal","-shm"})
        {
            var file=new FileInfo(_path+suffix);
            if(!file.Exists)continue;
            if(suffix is "-wal" or "-shm")throw new InvalidDataException();
            if(suffix.Length==0&&file.Length>MaximumDatabaseBytes)throw new StorageCapacityException();
            total=checked(total+file.Length);
        }
        if(total>MaximumDiskBytes)throw new StorageCapacityException();
    }
    private string? Fingerprint()
    {
        FileStream stream;
        try{stream=new FileStream(_path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite);}
        catch(FileNotFoundException){return null;}
        using(stream){if(stream.Length>MaximumDatabaseBytes)throw new StorageCapacityException();return Convert.ToHexString(SHA256.HashData(stream));}
    }
    private HistoryArchiveLoadResult BlockLoad(string reason){_blocked=reason;return new(null,reason);}
    private static Guid ParseId(string value)=>Guid.TryParseExact(value,"D",out var id)?id:throw new InvalidDataException();
    private static SqliteCommand Command(SqliteConnection db,SqliteTransaction? transaction,string sql,params (string Name,object? Value)[] values)
    {
        var command=db.CreateCommand();command.Transaction=transaction;command.CommandText=sql;
        foreach(var value in values)command.Parameters.AddWithValue(value.Name,value.Value??DBNull.Value);
        return command;
    }
    private static void Execute(SqliteConnection db,SqliteTransaction? transaction,string sql){using var command=Command(db,transaction,sql);command.ExecuteNonQuery();}
    private static long Scalar(SqliteConnection db,SqliteTransaction? transaction,string sql){using var command=Command(db,transaction,sql);return Convert.ToInt64(command.ExecuteScalar());}
    private static void Insert(SqliteConnection db,SqliteTransaction transaction,string sql,params (string Name,object? Value)[] values){using var command=Command(db,transaction,sql,values);command.ExecuteNonQuery();}
    private static bool IsStorageError(Exception ex)=>ex is SqliteException or IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException or OverflowException;
    private static string ErrorCode(Exception ex)=>ex is SqliteException sqlite&&sqlite.SqliteErrorCode is 11 or 26?"HistoryStorageInvalid":ex is SqliteException full&&full.SqliteErrorCode==13?"HistoryStorageCapacity":"HistoryStorageUnavailable";
    private sealed class UnsupportedSchemaException:Exception { }
    private sealed class StorageCapacityException:Exception { }
}
