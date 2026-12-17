using System.Text;
using System.Security.Cryptography;
using Lethen.Core;
using Lethen.Storage;
using Lethen.App.Services;
using Lethen.Windows;
internal static partial class Program
{
 private static async Task CheckPersistence()
 {
  string root=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"Lethen-bookmark-tests-"+Guid.NewGuid().ToString("N"));System.IO.Directory.CreateDirectory(root);
  ClipboardSnapshot Text(string text)=>new(1,null,new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes(text+"\0")}});
  void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS "+label);}
  string data=System.IO.Path.Combine(root,"Data");
  HistoryArchive Read()=>new SQLiteHistoryStore(data).Load().Archive??throw new Exception("Missing bookmark database");
  Guid pinnedId,secretId,collectionId;
  using(var history=new MemoryHistoryStore()){
   history.ConfigureSecurity(new AppSettings{SensitiveMode=SensitiveHistoryMode.Temporary});
   using var persistence=new HistoryPersistence(history,root,ClipboardPayloadValidator.TryValidateAndDescribe);
   persistence.Configure(new AppSettings());history.Add(Text("ordinary session text is not saved"));await persistence.FlushAsync();
   Check(Read().Entries.Count==1&&Read().BootSessionId is not null,"Boot-session capture persists ordinary records with a boot mark");
   history.Add(Text("ordinary pinned bookmark"));pinnedId=history.Entries[0].Id;history.TogglePin(pinnedId);await persistence.FlushAsync();
   Check(Read().Entries.Any(x=>x.Id==pinnedId),"Pinning itself saves an existing session entry");
   var group=history.CreateCollection("Permanent work");collectionId=group.Id;await persistence.FlushAsync();
   Check(Read().Collections.Single().Id==group.Id,"Empty collections survive independently of history mode");
   history.Add(Text("ThisIsMyPass594o7"));secretId=history.Entries[0].Id;history.SetCollectionMembership(secretId,group.Id,true);await persistence.FlushAsync();
   Check(Read().Entries.Count==3&&Read().Entries.Single(x=>x.Id==secretId).IsSensitive,"Collection membership explicitly saves a sensitive record");
   history.Clear();await persistence.FlushAsync();Check(history.Entries.Count==2&&Read().Entries.Count==2,"Clear preserves pins and collection bookmarks");
  }
  using(var history=new MemoryHistoryStore()){
   using var persistence=new HistoryPersistence(history,root,ClipboardPayloadValidator.TryValidateAndDescribe);persistence.Configure(new AppSettings());await persistence.FlushAsync();
   Check(history.Entries.Select(x=>x.Id).ToHashSet().SetEquals([pinnedId,secretId])&&history.Collections.Single().Id==collectionId,"Session-mode restart restores pins, passwords and collections");
   Check(history.Entries.Single(x=>x.Id==secretId).IsSensitive,"Sensitive classification survives restart even with default capture protection");
   history.CreateCollection("Another collection");history.TogglePin(pinnedId);history.Remove(pinnedId);history.SetCollectionMembership(secretId,collectionId,false);await persistence.FlushAsync();
   Check(Read().Entries.Count==1&&Read().Entries.Single().Id==secretId&&Read().Collections.Count==2,"Manual removal stays deleted; an unprotected ordinary-mode record lasts until reboot");
  }
  string legacyRoot=System.IO.Path.Combine(root,"legacy");System.IO.Directory.CreateDirectory(legacyRoot);
  using(var legacyHistory=new MemoryHistoryStore()){
   legacyHistory.Add(Text("old safe bookmark"));var id=legacyHistory.Entries[0].Id;legacyHistory.TogglePin(id);var group=legacyHistory.CreateCollection("Old collection");
   var writer=new SQLiteHistoryStore(legacyRoot);writer.Load();Check(writer.Save(legacyHistory.ExportArchive(new HashSet<Guid>(),true,0)).Success,"Legacy fixture prepared");
   string oldFile=System.IO.Path.Combine(legacyRoot,"history.db");var oldBytes=System.IO.File.ReadAllBytes(oldFile);
   using(var migrated=new MemoryHistoryStore()){
    using var persistence=new HistoryPersistence(migrated,legacyRoot,ClipboardPayloadValidator.TryValidateAndDescribe);persistence.Configure(new AppSettings());await persistence.FlushAsync();
    Check(migrated.Entries.Single().Id==id&&System.IO.File.Exists(System.IO.Path.Combine(legacyRoot,"Data","history.db"))&&System.IO.File.ReadAllBytes(oldFile).SequenceEqual(oldBytes),"Migration into Data preserves IDs and the original root database");
    migrated.TogglePin(id);migrated.Remove(id);await persistence.FlushAsync();
   }
   // Simulate a manually cleared database without deleting any fixture bytes.
   var current=System.IO.Path.Combine(legacyRoot,"Data","history.db");System.IO.File.Move(current,current+".retained-fixture");
   using var afterClear=new MemoryHistoryStore();using var afterPersistence=new HistoryPersistence(afterClear,legacyRoot,ClipboardPayloadValidator.TryValidateAndDescribe);afterPersistence.Configure(new AppSettings());await afterPersistence.FlushAsync();
   Check(afterClear.Entries.Count==0,"Migration marker prevents resurrection from the retained old root database");
  }
  string ordinaryRoot=System.IO.Path.Combine(root,"ordinary");System.IO.Directory.CreateDirectory(ordinaryRoot);
  var options=new AppSettings{HistoryRetentionDays=7};Guid ordinaryId;
  using(var history=new MemoryHistoryStore()){
   using var persistence=new HistoryPersistence(history,ordinaryRoot,ClipboardPayloadValidator.TryValidateAndDescribe);persistence.Configure(options);
   history.Add(Text("ordinary durable note with chosen retention"));ordinaryId=history.Entries[0].Id;await persistence.FlushAsync();
   persistence.Configure(new AppSettings());history.Add(Text("ordinary session note after disabling retention"));await persistence.FlushAsync();
   Check(new SQLiteHistoryStore(System.IO.Path.Combine(ordinaryRoot,"Data")).Load().Archive is {Entries.Count:2,BootSessionId:not null},"Switching to boot retention preserves existing and new ordinary records");
   persistence.Configure(options);await persistence.FlushAsync();Check(persistence.IsActive&&persistence.Error is null,"Changing retention preserves the current saved history");
  }
  using(var history=new MemoryHistoryStore()){
   using var persistence=new HistoryPersistence(history,ordinaryRoot,ClipboardPayloadValidator.TryValidateAndDescribe);persistence.Configure(options);await persistence.FlushAsync();
   Check(history.Entries.Count==2&&history.Entries.Any(x=>x.Id==ordinaryId),"Restart restores ordinary history when its retention mode is enabled");
  }
 }
 private static async Task CheckPersistenceFailures()
 {
  string root=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"Lethen-storage-failure-tests-"+Guid.NewGuid().ToString("N"));
  System.IO.Directory.CreateDirectory(root);
  ClipboardSnapshot Text(string value)=>new(1,null,new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes(value+"\0")}});
  void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS "+label);}
  var options=new AppSettings{HistoryRetentionDays=7};
  string corrupt=System.IO.Path.Combine(root,"corrupt");System.IO.Directory.CreateDirectory(corrupt);
  string corruptData=System.IO.Path.Combine(corrupt,"Data");System.IO.Directory.CreateDirectory(corruptData);
  string corruptFile=System.IO.Path.Combine(corruptData,"history.db");System.IO.File.WriteAllText(corruptFile,"synthetic invalid database");
  var before=System.IO.File.ReadAllBytes(corruptFile);
  using(var history=new MemoryHistoryStore()){
   using var persistence=new HistoryPersistence(history,corrupt,ClipboardPayloadValidator.TryValidateAndDescribe);
   persistence.Configure(options);history.Add(Text("ordinary note after rejected database"));await persistence.FlushAsync();
   Check(persistence.Error=="HistoryStorageInvalid"&&!persistence.IsActive&&history.Entries.Count==1&&System.IO.File.ReadAllBytes(corruptFile).SequenceEqual(before),"Rejected database preserves the file and new RAM history");
   persistence.Configure(new AppSettings());await persistence.FlushAsync();
   Check(persistence.Error=="HistoryStorageInvalid"&&System.IO.File.ReadAllBytes(corruptFile).SequenceEqual(before),"Boot retention cannot hide database errors or alter the rejected file");
  }
  string missing=System.IO.Path.Combine(root,"missing-portable-folder");
  using(var history=new MemoryHistoryStore()){
   using var persistence=new HistoryPersistence(history,missing,ClipboardPayloadValidator.TryValidateAndDescribe);
   persistence.Configure(options);history.Add(Text("ordinary note without writable portable directory"));await persistence.FlushAsync();
   Check(persistence.Error=="HistoryStorageUnavailable"&&history.Entries.Count==1&&!System.IO.Directory.Exists(missing),"Unavailable portable folder leaves history in RAM and creates no fallback directory");
  }
  foreach(bool readOnly in new[]{false,true}){
   string directory=System.IO.Path.Combine(root,readOnly?"readonly":"locked");System.IO.Directory.CreateDirectory(directory);
   string dataDirectory=System.IO.Path.Combine(directory,"Data");
   string file=System.IO.Path.Combine(dataDirectory,"history.db");
   using var history=new MemoryHistoryStore();
   using var persistence=new HistoryPersistence(history,directory,ClipboardPayloadValidator.TryValidateAndDescribe);
   int notifications=0;persistence.StateChanged+=()=>System.Threading.Interlocked.Increment(ref notifications);
   persistence.Configure(options);history.Add(Text("committed ordinary storage fixture"));await persistence.FlushAsync();
   var original=System.IO.File.ReadAllBytes(file);int previousNotifications=notifications;
   var attributes=System.IO.File.GetAttributes(file);System.IO.FileStream? locked=null;
   try{
    if(readOnly)System.IO.File.SetAttributes(file,attributes|System.IO.FileAttributes.ReadOnly);
    else locked=new System.IO.FileStream(file,System.IO.FileMode.Open,System.IO.FileAccess.ReadWrite,System.IO.FileShare.None);
    history.Add(Text("new ordinary note retained after write failure"));await persistence.FlushAsync();
    Check(persistence.Error=="HistoryStorageUnavailable"&&history.Entries.Count==2&&notifications>previousNotifications,readOnly?"Read-only save reports failure while preserving RAM history":"Busy database reports failure while preserving RAM history");
   }finally{locked?.Dispose();if(readOnly)System.IO.File.SetAttributes(file,attributes);}
   Check(System.IO.File.ReadAllBytes(file).SequenceEqual(original),"Failed write preserves the last committed database bytes");
   history.Add(Text("ordinary note after storage becomes available"));await persistence.FlushAsync();
   Check(persistence.Error is null&&new SQLiteHistoryStore(dataDirectory).Load().Archive!.Entries.Count==3,"A later successful save clears the warning and retains pending RAM entries");
  }
 }

}


