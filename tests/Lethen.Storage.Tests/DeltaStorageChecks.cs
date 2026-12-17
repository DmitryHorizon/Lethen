using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Lethen.Core;
using Lethen.Storage;
using Microsoft.Data.Sqlite;

internal static class DeltaStorageChecks
{
 public static void Run()
 {
  void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS "+label);}
  string root=Path.Combine(Path.GetTempPath(),"Lethen-delta-check-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);string file=Path.Combine(root,"history.db");
  var groups=new[]{new HistoryCollection(Guid.NewGuid(),"First","work"),new HistoryCollection(Guid.NewGuid(),"Second","heart"),new HistoryCollection(Guid.NewGuid(),"Third")};
  var records=Enumerable.Range(0,30).Select(i=>new HistoryRecord(Guid.NewGuid(),DateTimeOffset.UtcNow,false,null,new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes("Synthetic delta "+i+new string('x',65536)+"\0")}},[groups[i%3].Id])).ToArray();
  var archive=new HistoryArchive(HistoryArchive.CurrentSchemaVersion,groups,records){BootSessionId=Guid.NewGuid()};
  var store=new SQLiteHistoryStore(root);store.Load();Check(store.Save(archive).Success,"Large delta fixture saved");
  string Hash()=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
  string before=Hash();var beforeTime=File.GetLastWriteTimeUtc(file);ulong io=Written();bool unchangedSuccess=store.Save(archive with{Entries=archive.Entries.ToArray()}).Success;ulong identicalWrite=Written()-io;Check(unchangedSuccess,"Identical snapshot accepted");
  Check(identicalWrite==0&&Hash()==before&&File.GetLastWriteTimeUtc(file)==beforeTime,"Identical snapshot performs zero process write bytes and preserves database bytes");
  Dictionary<string,long> RowIds()
  {
   using var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=file,Pooling=false}.ToString());db.Open();using var command=db.CreateCommand();command.CommandText="SELECT entry_id,rowid FROM formats;";using var reader=command.ExecuteReader();var result=new Dictionary<string,long>();while(reader.Read())result.Add(reader.GetString(0),reader.GetInt64(1));return result;
  }
  var rowids=RowIds();archive=archive with{Entries=archive.Entries.Select((x,i)=>i==0?x with{IsPinned=true}:x).ToArray()};io=Written();bool pinSuccess=store.Save(archive).Success;ulong pinWrite=Written()-io;Check(pinSuccess,"Pin metadata saved incrementally");
  Check(pinWrite<256*1024&&RowIds().OrderBy(x=>x.Key).SequenceEqual(rowids.OrderBy(x=>x.Key)),"Pin updates small metadata pages without rewriting large payloads");
  archive=archive with{Entries=archive.Entries.Select((x,i)=>i==0?x with{CollectionIds=[groups[1].Id,groups[2].Id]}:x).ToArray()};Check(store.Save(archive).Success,"Membership changes saved incrementally");
  archive=archive with{Collections=[groups[2],groups[0],groups[1] with{Name="Renamed"}],Entries=archive.Entries.Reverse().ToArray()};Check(store.Save(archive).Success,"Entry and collection swaps avoid unique-position collisions");
  var loaded=new SQLiteHistoryStore(root).Load().Archive!;Check(loaded.Collections.SequenceEqual(archive.Collections)&&loaded.Entries.Select(x=>x.Id).SequenceEqual(archive.Entries.Select(x=>x.Id)),"Restart preserves both reordered lists");
  Check(RowIds().OrderBy(x=>x.Key).SequenceEqual(rowids.OrderBy(x=>x.Key)),"Reordering does not recreate stored payload rows");
  var payload=archive.Entries[0].Formats["UnicodeText"];payload[0]=(byte)'Z';Check(store.Save(archive).Success,"Mutated caller buffer is detected despite reusing the same snapshot object");
  Check(new SQLiteHistoryStore(root).Load().Archive!.Entries[0].Formats["UnicodeText"][0]==(byte)'Z',"Content hash cache cannot alias mutable caller payloads");
  archive=archive with{Collections=archive.Collections.Take(2).ToArray(),Entries=archive.Entries.Skip(1).Select(x=>x with{CollectionIds=x.CollectionIds.Where(id=>id!=groups[1].Id).ToArray()}).ToArray()};
  Check(store.Save(archive).Success,"Removing entries and a collection updates foreign keys atomically");
  loaded=new SQLiteHistoryStore(root).Load().Archive!;Check(loaded.Entries.Count==29&&loaded.Collections.Count==2&&loaded.Entries.All(x=>x.CollectionIds.All(id=>id!=groups[1].Id)),"Removed records and memberships cannot reappear");
  // Alter a synthetic database externally, then submit even the same cached archive.
  using(var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=file,Pooling=false}.ToString())){db.Open();using var command=db.CreateCommand();command.CommandText="UPDATE collections SET name='external fixture';";command.ExecuteNonQuery();}
  string external=Hash();Check(store.Save(archive).Error=="HistoryStorageChanged"&&Hash()==external,"No-op optimization cannot bypass the external-change guard");
  Console.WriteLine($"DELTA_IO identical={identicalWrite} pin={pinWrite}");
  string randomRoot=Path.Combine(Path.GetTempPath(),"Lethen-random-delta-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(randomRoot);var writer=new SQLiteHistoryStore(randomRoot);writer.Load();
  var random=new Random(90210);var current=new HistoryArchive(HistoryArchive.CurrentSchemaVersion,[],[]){BootSessionId=Guid.NewGuid()};
  for(int step=0;step<180;step++)
  {
   var entries=current.Entries.ToList();var collections=current.Collections.ToList();
   switch(random.Next(8))
   {
    case 0:entries.Insert(random.Next(entries.Count+1),new(Guid.NewGuid(),DateTimeOffset.UtcNow,false,null,new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes("random synthetic fixture "+step+"\0")}},[]));break;
    case 1:if(entries.Count>0){int at=random.Next(entries.Count);entries[at]=entries[at] with{IsPinned=!entries[at].IsPinned};}break;
    case 2:if(entries.Count>1){int at=random.Next(entries.Count);var item=entries[at];entries.RemoveAt(at);entries.Insert(random.Next(entries.Count+1),item);}break;
    case 3:if(entries.Count>0){int at=random.Next(entries.Count);entries[at]=entries[at] with{Formats=new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes("edited random fixture "+step+"\0")}}};}break;
    case 4:if(entries.Count>0)entries.RemoveAt(random.Next(entries.Count));break;
    case 5:if(collections.Count<6)collections.Insert(random.Next(collections.Count+1),new(Guid.NewGuid(),"Random group "+step));else collections.Reverse();break;
    case 6:if(collections.Count>0){var removed=collections[random.Next(collections.Count)].Id;collections.RemoveAll(x=>x.Id==removed);entries=entries.Select(x=>x with{CollectionIds=x.CollectionIds.Where(id=>id!=removed).ToArray()}).ToList();}break;
    case 7:if(entries.Count>0&&collections.Count>0){int at=random.Next(entries.Count);var id=collections[random.Next(collections.Count)].Id;var member=entries[at].CollectionIds.ToHashSet();if(!member.Add(id))member.Remove(id);entries[at]=entries[at] with{CollectionIds=member.ToArray()};}break;
   }
   current=current with{Collections=collections.ToArray(),Entries=entries.ToArray()};if(!writer.Save(current).Success)throw new Exception("Random delta save "+step);
   var actual=new SQLiteHistoryStore(randomRoot).Load().Archive??throw new Exception("Random delta load "+step);
   if(actual.BootSessionId!=current.BootSessionId||!actual.Collections.SequenceEqual(current.Collections)||actual.Entries.Count!=current.Entries.Count)throw new Exception("Random metadata mismatch "+step);
   for(int i=0;i<entries.Count;i++)if(actual.Entries[i].Id!=entries[i].Id||actual.Entries[i].IsPinned!=entries[i].IsPinned||!actual.Entries[i].CollectionIds.ToHashSet().SetEquals(entries[i].CollectionIds)||!actual.Entries[i].Formats["UnicodeText"].SequenceEqual(entries[i].Formats["UnicodeText"]))throw new Exception("Random entry mismatch "+step);
  }
  Check(true,"180 mixed incremental changes match a fresh database reload after every commit");
 }
 [StructLayout(LayoutKind.Sequential)]private struct Io{public ulong ReadOps,WriteOps,OtherOps,ReadBytes,WriteBytes,OtherBytes;}
 [DllImport("kernel32.dll")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool GetProcessIoCounters(nint process,out Io counters);
 private static ulong Written(){using var process=Process.GetCurrentProcess();if(!GetProcessIoCounters(process.Handle,out var io))throw new Exception("Cannot measure process IO");return io.WriteBytes;}
}

