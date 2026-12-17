using System.Security.Cryptography;
using System.Text;
using Lethen.Core;
using Lethen.Storage;
using Microsoft.Data.Sqlite;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Reflection;

if(args is ["--delta-only"]){DeltaStorageChecks.Run();return 0;}
if(args is ["--write-perf"])return StorageWriteProbe.Run();
if(args is ["--crash-writer",var crashPath])return CrashWriter(crashPath);

var root=Path.Combine(Path.GetTempPath(),"Lethen-history-storage-tests-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
int passed=0,failed=0;
Run("Construction, missing Load and Load-required guard never create files",()=>{
    string dir=Case();var store=new SQLiteHistoryStore(dir);
    Check(Directory.GetFileSystemEntries(dir).Length==0,"Constructor touched disk");
    Check(!store.Save(Fixture()).Success,"Save before Load was allowed");
    Check(store.Load() is {Archive:null,Error:null},"Missing load failed");
    Check(Directory.GetFileSystemEntries(dir).Length==0,"Missing load created files");
});
Run("Binary snapshot retains order, IDs, time, pins, collections and bytes",()=>{
    string dir=Case();var store=new SQLiteHistoryStore(dir);store.Load();var archive=Fixture();
    Check(store.Save(archive).Success,"Initial save failed");
    var loaded=new SQLiteHistoryStore(dir).Load();Check(loaded.Error is null&&loaded.Archive is not null,"Load failed");
    Check(loaded.Archive!.Collections.SequenceEqual(archive.Collections),"Collections differ");
    Check(loaded.Archive.Entries.Select(x=>x.Id).SequenceEqual(archive.Entries.Select(x=>x.Id)),"Order differs");
    var a=archive.Entries[0];var b=loaded.Archive.Entries[0];
    Check(a.CreatedUtc==b.CreatedUtc&&a.IsPinned==b.IsPinned&&a.SourcePath==b.SourcePath&&a.CollectionIds.SequenceEqual(b.CollectionIds),"Metadata differs");
    Check(a.Formats["UnicodeText"].SequenceEqual(b.Formats["UnicodeText"]),"Binary format differs");
    Check(store.Save(archive with {Entries=archive.Entries.Take(1).ToArray()}).Success,"Second transaction failed");
    Check(new SQLiteHistoryStore(dir).Load().Archive!.Entries.Count==1,"Snapshot was appended instead of replaced");
});
Run("Corrupt and future files are never overwritten",()=>{
    foreach(bool future in new[]{false,true}){
        string dir=Case(),path=Path.Combine(dir,"history.db");
        if(future){using var db=Connection(path);Sql(db,$"PRAGMA user_version={HistoryArchive.CurrentSchemaVersion+1};");}
        else File.WriteAllBytes(path,Encoding.UTF8.GetBytes("synthetic invalid database fixture"));
        string before=Hash(path);var store=new SQLiteHistoryStore(dir);var load=store.Load();
        Check(load.Archive is null&&load.Error==(future?"HistoryStorageNewer":"HistoryStorageInvalid"),"Invalid load was accepted");
        Check(!store.Save(Fixture()).Success&&Hash(path)==before,"Invalid file changed");
    }
});
Run("Existing empty SQLite is not initialized",()=>{
    string dir=Case(),path=Path.Combine(dir,"history.db");using(var db=Connection(path)){Sql(db,"PRAGMA user_version=0;");}
    string before=Hash(path);var store=new SQLiteHistoryStore(dir);Check(store.Load().Error=="HistoryStorageInvalid","Empty SQLite accepted");
    Check(!store.Save(Fixture()).Success&&Hash(path)==before,"Existing empty SQLite was overwritten");
});
Run("External changes after load block snapshot replacement",()=>{
    string dir=Case(),path=Path.Combine(dir,"history.db");var store=new SQLiteHistoryStore(dir);store.Load();Check(store.Save(Fixture()).Success,"Setup failed");
    using(var db=Connection(path)){Sql(db,"UPDATE collections SET name='Externally edited';");}
    string before=Hash(path);Check(store.Save(Fixture()).Error=="HistoryStorageChanged","External mutation not detected");
    Check(Hash(path)==before,"External mutation overwritten");
});
Run("Failed writer leaves the committed snapshot intact",()=>{
    string dir=Case(),path=Path.Combine(dir,"history.db");var store=new SQLiteHistoryStore(dir);store.Load();var original=Fixture();Check(store.Save(original).Success,"Setup failed");
    using(var blocker=Connection(path)){
        Sql(blocker,"BEGIN IMMEDIATE;");
        Check(!store.Save(original with {Entries=[]}).Success,"Concurrent writer unexpectedly succeeded");
        Sql(blocker,"ROLLBACK;");
    }
    Check(new SQLiteHistoryStore(dir).Load().Archive!.Entries.Count==original.Entries.Count,"Failed transaction changed snapshot");
    Check(store.Save(original with{Entries=original.Entries.Take(1).ToArray()}).Success&&new SQLiteHistoryStore(dir).Load().Archive!.Entries.Count==1,"Failed transaction corrupted the cached delta baseline");
});
Run("Read-only file cannot be replaced",()=>{
    string dir=Case(),path=Path.Combine(dir,"history.db");var store=new SQLiteHistoryStore(dir);store.Load();Check(store.Save(Fixture()).Success,"Setup failed");
    string before=Hash(path);var attributes=File.GetAttributes(path);File.SetAttributes(path,attributes|FileAttributes.ReadOnly);
    try{Check(!store.Save(Fixture() with {Entries=[]}).Success,"Read-only save succeeded");Check(Hash(path)==before,"Read-only file changed");}
    finally{File.SetAttributes(path,attributes);}
});
Run("Caps and dangling references are rejected before a database is created",()=>{
    var valid=Fixture();var record=valid.Entries[0];
    var invalid=new[]{
        valid with {Entries=Enumerable.Range(0,501).Select(_=>record with {Id=Guid.NewGuid()}).ToArray()},
        valid with {Entries=[record with {Formats=new Dictionary<string,byte[]>{{"PNG",new byte[MemoryHistoryStore.MaximumItemBytes+1]}}}]},
        valid with {Entries=[record with {CollectionIds=[Guid.NewGuid()]}]},
        valid with {Collections=[valid.Collections[0],valid.Collections[0] with {Id=Guid.NewGuid()}]},
        valid with {Entries=[record with {Formats=new Dictionary<string,byte[]>{{"Unknown",[1,2]}}}]}
    };
    foreach(var archive in invalid){string dir=Case();var store=new SQLiteHistoryStore(dir);store.Load();Check(!store.Save(archive).Success,"Malformed archive accepted");Check(Directory.GetFileSystemEntries(dir).Length==0,"Malformed archive created database");}
});
Run("Error results contain only stable localization codes",()=>{
    string dir=Case(),path=Path.Combine(dir,"history.db");File.WriteAllText(path,"private synthetic fixture content must not enter errors");
    var result=new SQLiteHistoryStore(dir).Load();Check(result.Error=="HistoryStorageInvalid","Error contained details or was unstable");
});
Run("Legacy schema loads unchanged and migrates only with an explicit snapshot save",()=>{
    string dir=Case(),path=Path.Combine(dir,"history.db");var creator=new SQLiteHistoryStore(dir);creator.Load();var original=Fixture();
    Check(creator.Save(original).Success,"Legacy setup failed");MakeLegacy(path);
    string before=Hash(path);var store=new SQLiteHistoryStore(dir);var loaded=store.Load();
    Check(loaded.Error is null&&loaded.Archive?.SchemaVersion==HistoryArchive.CurrentSchemaVersion,"Legacy load did not normalize the DTO");
    Check(loaded.Archive!.Entries.All(x=>!x.IsSensitive&&x.ExpiresAtUtc is null),"Legacy flags were invented");
    Check(Hash(path)==before&&Schema(path)==1,"Load migrated legacy database on disk");
    Check(loaded.Archive.Entries.Select(x=>x.Id).SequenceEqual(original.Entries.Select(x=>x.Id)),"Legacy entries changed identity/order");
    var entry=loaded.Archive.Entries[0];
    // An old ordinary note can become sensitive after editing much later.
    var sensitive=entry with {IsSensitive=true,IsPinned=true,ExpiresAtUtc=entry.CreatedUtc.AddDays(30).AddSeconds(30)};
    var updated=loaded.Archive with {Entries=[sensitive,..loaded.Archive.Entries.Skip(1)]};
    Check(store.Save(updated).Success&&Schema(path)==HistoryArchive.CurrentSchemaVersion,"Explicit save did not migrate schema 1");
    var restored=new SQLiteHistoryStore(dir).Load();
    Check(restored.Error is null&&restored.Archive!.Entries[0].IsSensitive&&restored.Archive.Entries[0].ExpiresAtUtc==sensitive.ExpiresAtUtc,"Sensitive state/deadline did not survive migration");
    Check(restored.Archive!.Entries.Select(x=>x.Id).SequenceEqual(original.Entries.Select(x=>x.Id))&&restored.Archive.Entries[1].Formats["UnicodeText"].SequenceEqual(original.Entries[1].Formats["UnicodeText"]),"Migration lost unrelated entries or payload");
});
Run("Collection icons survive schema2 migration and validate before replacing snapshots",()=>{
    string dir=Case(),path=Path.Combine(dir,"history.db");var creator=new SQLiteHistoryStore(dir);creator.Load();var original=Fixture();
    Check(creator.Save(original).Success,"Icon migration setup failed");
    using(var db=Connection(path))Sql(db,"BEGIN IMMEDIATE; DROP TABLE session_state; ALTER TABLE collections DROP COLUMN icon; PRAGMA user_version=2; COMMIT;");
    string before=Hash(path);var store=new SQLiteHistoryStore(dir);var loaded=store.Load();
    Check(loaded.Error is null&&loaded.Archive!.Collections.All(x=>x.Icon=="folder")&&Hash(path)==before&&Schema(path)==2,"Schema2 load changed bytes or icon default");
    var updated=loaded.Archive! with{Collections=[loaded.Archive!.Collections[0] with{Icon="emoji:e01"},new HistoryCollection(Guid.NewGuid(),"Other icon","work")]};
    Check(store.Save(updated).Success&&Schema(path)==HistoryArchive.CurrentSchemaVersion,"Schema2 icon migration failed");
    var restored=new SQLiteHistoryStore(dir).Load();Check(restored.Archive!.Collections.SequenceEqual(updated.Collections),"Icon or collection order changed");
    Check(restored.Archive.Entries.Select(x=>x.Id).SequenceEqual(original.Entries.Select(x=>x.Id))&&restored.Archive.Entries[0].CollectionIds.SequenceEqual(original.Entries[0].CollectionIds),"Icon migration changed records or membership");
    string committed=Hash(path);
    foreach(string bad in new[]{"", "unknown", "emoji:../private", "emoji:e\0hidden", "emoji:"+new string('a',80)})
        Check(!store.Save(updated with{Collections=[updated.Collections[0] with{Icon=bad}]}).Success&&Hash(path)==committed,"Invalid icon replaced committed snapshot");
    using(var db=Connection(path))Sql(db,"UPDATE collections SET icon='emoji:'||char(0)||'hidden';");
    string invalid=Hash(path);var rejected=new SQLiteHistoryStore(dir);Check(rejected.Load().Error=="HistoryStorageInvalid"&&Hash(path)==invalid,"Untrusted stored icon was accepted or changed");
});
Run("Schema3 loads read-only and boot metadata migrates atomically",()=>{
    string dir=Case(),path=Path.Combine(dir,"history.db");var creator=new SQLiteHistoryStore(dir);creator.Load();var original=Fixture();Check(creator.Save(original).Success,"Schema3 setup");
    using(var db=Connection(path))Sql(db,"BEGIN IMMEDIATE; DROP TABLE session_state; PRAGMA user_version=3; COMMIT;");
    string before=Hash(path);var store=new SQLiteHistoryStore(dir);var loaded=store.Load();
    Check(loaded.Error is null&&loaded.Archive!.BootSessionId is null&&Hash(path)==before&&Schema(path)==3,"Schema3 read changed bytes");
    Guid boot=Guid.NewGuid();Check(store.Save(loaded.Archive! with{BootSessionId=boot}).Success,"Schema3 migration failed");
    var restored=new SQLiteHistoryStore(dir).Load().Archive!;Check(restored.BootSessionId==boot&&restored.Entries.Select(x=>x.Id).SequenceEqual(original.Entries.Select(x=>x.Id)),"Boot mark or records lost");
    string committed=Hash(path);Check(!store.Save(restored with{BootSessionId=Guid.Empty}).Success&&Hash(path)==committed,"Empty boot mark accepted");
    using(var db=Connection(path))Sql(db,"UPDATE session_state SET boot_id='invalid';");
    string invalid=Hash(path);Check(new SQLiteHistoryStore(dir).Load().Error=="HistoryStorageInvalid"&&Hash(path)==invalid,"Invalid boot mark accepted or modified");
});
Run("Pinned sensitive records retain their deadline without renewing it",()=>{
    string dir=Case();var store=new SQLiteHistoryStore(dir);store.Load();var archive=Fixture();var record=archive.Entries[0];
    var sensitive=record with {IsSensitive=true,IsPinned=true,ExpiresAtUtc=record.CreatedUtc.AddSeconds(30)};
    archive=archive with {Entries=[sensitive]};Check(store.Save(archive).Success,"Sensitive pin save failed");
    var loaded=store.Load();Check(loaded.Error is null&&loaded.Archive!.Entries[0].IsSensitive&&loaded.Archive.Entries[0].ExpiresAtUtc==sensitive.ExpiresAtUtc,"Sensitive pin metadata changed");
    Check(store.Save(loaded.Archive!).Success,"Second sensitive pin snapshot failed");
    var second=store.Load();Check(second.Archive!.Entries[0].ExpiresAtUtc==sensitive.ExpiresAtUtc,"Saving extended the sensitive deadline");
});
Run("Invalid sensitivity metadata never replaces an existing snapshot",()=>{
    string dir=Case(),path=Path.Combine(dir,"history.db");var store=new SQLiteHistoryStore(dir);store.Load();var archive=Fixture();
    Check(store.Save(archive).Success,"Sensitive validation setup failed");string before=Hash(path);var record=archive.Entries[0];
    var invalid=new[]{
        record with {IsSensitive=true,IsPinned=false,CollectionIds=[],ExpiresAtUtc=record.CreatedUtc.AddSeconds(30)},
        record with {IsSensitive=true,ExpiresAtUtc=null},
        record with {IsSensitive=true,ExpiresAtUtc=record.CreatedUtc},
        record with {IsSensitive=false,ExpiresAtUtc=record.CreatedUtc.AddSeconds(30)}
    };
    foreach(var entry in invalid){Check(!store.Save(archive with {Entries=[entry]}).Success,"Invalid sensitivity metadata accepted");Check(Hash(path)==before,"Rejected sensitivity metadata replaced data");}
});
Run("Forced child crash recovers only our own hot-journal snapshot",()=>{
    foreach(string variant in new[]{"own","legacy","foreign","future","readonly"}){
        Console.WriteLine("Crash case: "+variant);
        string dir=Case(),path=Path.Combine(dir,"history.db");var store=new SQLiteHistoryStore(dir);store.Load();
        var original=Fixture();
        // Enough original pages for a real flushed rollback journal and cache spill.
        var payload=Encoding.Unicode.GetBytes(new string('n',2*1024*1024)+"\0");
        original=original with {Entries=[original.Entries[0] with {Formats=new Dictionary<string,byte[]>{{"UnicodeText",payload}}}]};
        Check(store.Save(original).Success,"Crash setup failed");
        if(variant=="legacy")MakeLegacy(path);
        CrashDuringWrite(path);
        string journalPath=path+"-journal";
        Check(File.Exists(journalPath)&&new FileInfo(journalPath).Length>512,"Crash did not leave journal data");
        using(var journal=new FileStream(journalPath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){
            var magic=new byte[8];journal.ReadExactly(magic);
            Check(magic.SequenceEqual(new byte[]{0xD9,0xD5,0x05,0xF9,0x20,0xA1,0x63,0xD7}),"Crash journal was not hot");
        }
        if(variant is "foreign" or "future"){
            using var file=new FileStream(path,FileMode.Open,FileAccess.Write,FileShare.None);
            var value=new byte[4];BinaryPrimitives.WriteUInt32BigEndian(value,variant=="future"?(uint)HistoryArchive.CurrentSchemaVersion+1:0u);
            file.Position=variant=="future"?60:68;file.Write(value);file.Flush(true);
        }
        var attributes=File.GetAttributes(path);
        if(variant=="readonly")File.SetAttributes(path,attributes|FileAttributes.ReadOnly);
        try{
            string databaseBefore=Hash(path),journalBefore=Hash(journalPath);
            var recovering=new SQLiteHistoryStore(dir);var loaded=recovering.Load();
            if(variant is "own" or "legacy"){
                Check(loaded.Error is null&&loaded.Archive is not null,"Own hot journal was not recovered: "+loaded.Error);
                Check(loaded.Archive!.Collections.SequenceEqual(original.Collections)&&loaded.Archive.Entries.Count==1,"Uncommitted metadata became visible");
                Check(loaded.Archive.Entries[0].Id==original.Entries[0].Id&&loaded.Archive.Entries[0].Formats["UnicodeText"].SequenceEqual(payload),"Uncommitted payload became visible");
                if(variant=="legacy")Check(Schema(path)==1,"Crashed migration did not roll back its schema change");
                Check(recovering.Save(original).Success,"Recovered fingerprint blocked a subsequent valid save");
                Check(Schema(path)==HistoryArchive.CurrentSchemaVersion,"Recovered snapshot save did not leave the current schema");
            }else{
                Check(loaded.Archive is null&&loaded.Error is not null,"Unsafe recovery was accepted");
                Check(!recovering.Save(original).Success,"Failed Load still authorized a Save");
                Check(Hash(path)==databaseBefore&&Hash(journalPath)==journalBefore,"Rejected recovery changed database or journal");
                if(variant=="foreign")Check(loaded.Error=="HistoryStorageInvalid","Foreign journal error differs");
                if(variant=="future")Check(loaded.Error=="HistoryStorageNewer","Future journal error differs");
            }
        }finally{if(variant=="readonly")File.SetAttributes(path,attributes);}
    }
});
Console.WriteLine($"Storage: {passed} passed, {failed} failed. Synthetic fixtures retained in a unique temporary directory.");
return failed==0?0:1;

void Run(string name,Action test){try{test();passed++;Console.WriteLine("PASS "+name);}catch(Exception ex){failed++;Console.WriteLine("FAIL "+name+" ("+ex.GetType().Name+")");if(ex is InvalidOperationException)Console.WriteLine(ex.Message);}}
string Case(){string dir=Path.Combine(root,Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);return dir;}
static void Check(bool condition,string message){if(!condition)throw new InvalidOperationException(message);}
static string Hash(string path)=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
static SqliteConnection Connection(string path){var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Pooling=false,DefaultTimeout=1}.ToString());db.Open();return db;}
static void Sql(SqliteConnection db,string sql){using var cmd=db.CreateCommand();cmd.CommandText=sql;cmd.ExecuteNonQuery();}
static long Schema(string path){using var db=Connection(path);using var cmd=db.CreateCommand();cmd.CommandText="PRAGMA user_version;";return Convert.ToInt64(cmd.ExecuteScalar());}
static void MakeLegacy(string path){using var db=Connection(path);Sql(db,"BEGIN IMMEDIATE; DROP TABLE session_state; ALTER TABLE collections DROP COLUMN icon; ALTER TABLE entries DROP COLUMN sensitive; ALTER TABLE entries DROP COLUMN expires_utc; PRAGMA user_version=1; COMMIT;");}
static HistoryArchive Fixture(){
    var collection=new HistoryCollection(Guid.NewGuid(),"Synthetic work");
    HistoryRecord Record(string text,bool pinned)=>new(Guid.NewGuid(),new DateTimeOffset(2026,11,2,0,0,0,TimeSpan.Zero),pinned,"C:\\Synthetic\\Source.exe",new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes(text+"\0")}},[collection.Id]);
    return new(HistoryArchive.CurrentSchemaVersion,[collection],[Record("newer synthetic note",true),Record("older synthetic note",false)]);
}
static void CrashDuringWrite(string fixturePath)
{
    string host=Environment.ProcessPath is {} processPath&&Path.GetFileNameWithoutExtension(processPath).Equals("dotnet",StringComparison.OrdinalIgnoreCase)?processPath:"dotnet";
    var start=new ProcessStartInfo(host){UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};
    start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);start.ArgumentList.Add("--crash-writer");start.ArgumentList.Add(fixturePath);
    using var child=Process.Start(start)??throw new InvalidOperationException("Could not start owned crash fixture");
    // Process.Start returned this owned child; keep its handle even if Windows
    // has not initialized MainModule yet. Never search for or attach to a PID.
    bool verified=!child.SafeHandle.IsInvalid;
    try{
        // Only this newly created dotnet process is eligible for termination.
        // Keep its process handle and start time; never find/kill processes by name.
        int childId=child.Id;DateTime started=child.StartTime;
        Check(verified,"Owned crash helper handle is invalid");
        var ready=child.StandardOutput.ReadLineAsync();
        Check(ready.Wait(TimeSpan.FromSeconds(20))&&ready.Result=="READY","Crash writer did not flush its transaction");
        Check(!child.HasExited&&child.Id==childId&&child.StartTime==started,"Owned crash writer identity changed");
        child.Kill(entireProcessTree:false);
        Check(child.WaitForExit(10000),"Owned crash writer did not terminate");
    }finally{
        if(verified&&!child.HasExited){child.Kill(entireProcessTree:false);child.WaitForExit(10000);}
    }
}
static int CrashWriter(string fixturePath)
{
    try{
        string path=Path.GetFullPath(fixturePath);
        string? dir=Path.GetDirectoryName(path),fixtureRoot=Path.GetDirectoryName(dir);
        const string prefix="Lethen-history-storage-tests-";
        string rootName=Path.GetFileName(fixtureRoot)??"";
        Check(Path.GetFileName(path)=="history.db"&&Guid.TryParseExact(Path.GetFileName(dir),"N",out _)&&
            rootName.StartsWith(prefix,StringComparison.Ordinal)&&Guid.TryParseExact(rootName[prefix.Length..],"N",out _)&&
            string.Equals(Path.GetDirectoryName(fixtureRoot)?.TrimEnd(Path.DirectorySeparatorChar),Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar),StringComparison.OrdinalIgnoreCase),"Crash helper requires its own temporary fixture");
        using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Mode=SqliteOpenMode.ReadWrite,Pooling=false,DefaultTimeout=2}.ToString());db.Open();
        Sql(db,"PRAGMA journal_mode=DELETE; PRAGMA synchronous=FULL; PRAGMA cache_size=8; PRAGMA cache_spill=ON; PRAGMA temp_store=MEMORY;");
        using var transaction=db.BeginTransaction(deferred:false);
        using(var version=db.CreateCommand()){
            version.Transaction=transaction;version.CommandText="PRAGMA user_version;";
            if(Convert.ToInt64(version.ExecuteScalar())==1){
                using var migrate=db.CreateCommand();migrate.Transaction=transaction;
                migrate.CommandText="ALTER TABLE entries ADD COLUMN sensitive INTEGER NOT NULL DEFAULT 0 CHECK(sensitive IN(0,1)); ALTER TABLE entries ADD COLUMN expires_utc INTEGER; PRAGMA user_version=2;";migrate.ExecuteNonQuery();
            }
        }
        using(var command=db.CreateCommand()){
            command.Transaction=transaction;command.CommandText="UPDATE formats SET payload=randomblob(length(payload)); UPDATE collections SET name='uncommitted crash fixture';";command.ExecuteNonQuery();
        }
        // No commit/dispose until parent forcibly terminates this exact child.
        Console.WriteLine("READY");Console.Out.Flush();Thread.Sleep(TimeSpan.FromSeconds(60));return 1;
    }catch(Exception ex){Console.Error.WriteLine("Crash fixture failed ("+ex.GetType().Name+")");return 1;}
}



