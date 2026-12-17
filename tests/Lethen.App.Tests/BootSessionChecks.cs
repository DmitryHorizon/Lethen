using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Lethen.App;
using Lethen.App.Services;
using Lethen.App.Views;
using Lethen.Core;
using Lethen.Storage;
using Lethen.Windows;

internal static partial class Program
{
 private static async Task CheckBootHistory(App app)
 {
  void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS "+label);}
  Guid bootA=Guid.NewGuid(),bootB=Guid.NewGuid();
  string Root(){var path=System.IO.Path.Combine(System.IO.Path.GetTempPath(),"Lethen-boot-check-"+Guid.NewGuid().ToString("N"));System.IO.Directory.CreateDirectory(path);return path;}
  ClipboardSnapshot Note(string value)=>new(1,null,new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes(value+"\0")}});
  string root=Root();Guid ordinary,pin,member,group;
  using(var history=new MemoryHistoryStore())using(var persistence=new HistoryPersistence(history,root,ClipboardPayloadValidator.TryValidateAndDescribe,()=>bootA))
  {
   persistence.Configure(new());history.Add(Note("ordinary boot fixture"));ordinary=history.Entries[0].Id;
   history.Add(Note("pinned boot fixture"));pin=history.Entries[0].Id;history.TogglePin(pin);
   group=history.CreateCollection("boot collection").Id;history.Add(Note("membership boot fixture"));member=history.Entries[0].Id;history.SetCollectionMembership(member,group,true);
   // Dispose must flush without waiting for the debounce, as a real tray exit does.
  }
  var persisted=new SQLiteHistoryStore(System.IO.Path.Combine(root,"Data")).Load();
  Check(persisted.Archive?.BootSessionId==bootA&&persisted.Archive.Entries.Count==3,"Tray-style exit flushes ordinary entries and boot identity atomically");
  using(var history=new MemoryHistoryStore())using(var persistence=new HistoryPersistence(history,root,ClipboardPayloadValidator.TryValidateAndDescribe,()=>bootA))
  {persistence.Configure(new());Check(history.Entries.Select(x=>x.Id).ToHashSet().SetEquals([ordinary,pin,member]),"Same Windows boot restores ordinary records after Lethen exits");await persistence.FlushAsync();}
  using(var history=new MemoryHistoryStore())using(var persistence=new HistoryPersistence(history,root,ClipboardPayloadValidator.TryValidateAndDescribe,()=>bootB))
  {persistence.Configure(new());Check(history.Entries.Select(x=>x.Id).ToHashSet().SetEquals([pin,member])&&history.Collections.Single().Id==group,"Confirmed new Windows boot removes only unprotected session records");await persistence.FlushAsync();}
  Check(new SQLiteHistoryStore(System.IO.Path.Combine(root,"Data")).Load().Archive is {BootSessionId:var id,Entries.Count:2}&&id==bootB,"Boot cleanup commits with the new boot mark");
  string unknownRoot=Root();
  using(var h=new MemoryHistoryStore())using(var p=new HistoryPersistence(h,unknownRoot,ClipboardPayloadValidator.TryValidateAndDescribe,()=>bootA)){p.Configure(new());h.Add(Note("unknown boot must not erase me"));}
  string unknownFile=System.IO.Path.Combine(unknownRoot,"Data","history.db");var before=System.IO.File.ReadAllBytes(unknownFile);
  using(var h=new MemoryHistoryStore())using(var p=new HistoryPersistence(h,unknownRoot,ClipboardPayloadValidator.TryValidateAndDescribe,()=>null)){p.Configure(new());h.Add(Note("RAM on boot identification failure"));await p.FlushAsync();Check(p.Error=="HistoryBootSessionUnavailable","Unavailable boot identity produces a visible storage warning");}
  Check(System.IO.File.ReadAllBytes(unknownFile).SequenceEqual(before),"Unknown boot cannot rewrite or purge an existing session database");
  string durableRoot=Root();var week=new AppSettings{HistoryRetentionDays=7};
  using(var h=new MemoryHistoryStore())using(var p=new HistoryPersistence(h,durableRoot,ClipboardPayloadValidator.TryValidateAndDescribe,()=>bootA)){p.Configure(week);h.Add(Note("week retention fixture"));}
  using(var h=new MemoryHistoryStore())using(var p=new HistoryPersistence(h,durableRoot,ClipboardPayloadValidator.TryValidateAndDescribe,()=>bootB)){p.Configure(week);Check(h.Entries.Count==1,"Day-based retention survives Windows reboot");p.Configure(new());}
  using(var h=new MemoryHistoryStore())using(var p=new HistoryPersistence(h,durableRoot,ClipboardPayloadValidator.TryValidateAndDescribe,()=>bootA)){p.Configure(new());Check(h.Entries.Count==0,"Switching to boot retention applies cleanup on the next different boot");}
  string hybridRoot=Root();
  HistoryPersistence Hybrid(MemoryHistoryStore h,int? sequence)=>new(h,hybridRoot,ClipboardPayloadValidator.TryValidateAndDescribe,()=>bootA,()=>sequence);
  using(var h=new MemoryHistoryStore())using(var p=Hybrid(h,100))
  {
   p.Configure(new());h.Add(Note("ordinary"));h.Add(Note("pin"));h.TogglePin(h.Entries[0].Id);
   var collection=h.CreateCollection("persistent").Id;h.Add(Note("member"));h.SetCollectionMembership(h.Entries[0].Id,collection,true);
  }
  using(var db=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder{DataSource=System.IO.Path.Combine(hybridRoot,"Data","history.db"),Pooling=false}.ToString()))
  {
   db.Open();using var cmd=db.CreateCommand();cmd.CommandText="ALTER TABLE session_state DROP COLUMN startup_event; ALTER TABLE session_state DROP COLUMN boot_sequence; PRAGMA user_version=4;";cmd.ExecuteNonQuery();
  }
  using(var h=new MemoryHistoryStore())using(var p=Hybrid(h,100)){p.Configure(new());Check(h.Entries.Count==3,"First launch over 0.19.0 retains current records");}
  using(var h=new MemoryHistoryStore())using(var p=Hybrid(h,null)){p.Configure(new());Check(h.Entries.Count==3,"Unavailable optional counter preserves records");}
  using(var h=new MemoryHistoryStore())using(var p=Hybrid(h,101)){p.Configure(new());Check(h.Entries.Count==2 && h.Entries.Any(x=>x.IsPinned) && h.Collections.Count==1,"Changed startup counter with unchanged GUID clears only ordinary history");}
  using(var h=new MemoryHistoryStore())using(var p=Hybrid(h,101)){p.Configure(new());h.Add(Note("new boot ordinary"));}
  using(var h=new MemoryHistoryStore())using(var p=Hybrid(h,101)){p.Configure(new());Check(h.Entries.Count==3,"Relaunch in new boot keeps its ordinary records");}
  foreach(bool encrypted in new[]{false,true})
  {
   string location=Root();
   const string password="boot test";
   HistoryPersistence Open(MemoryHistoryStore history,long? startupEvent)
   {
    string data=System.IO.Path.Combine(location,"Data");
    var store=encrypted&&EncryptedHistoryStore.IsProtectedProfile(data)
     ? EncryptedHistoryStore.OpenProtectedProfile(data,password):null;
    return new(history,location,ClipboardPayloadValidator.TryValidateAndDescribe,()=>bootA,()=>126,store,()=>startupEvent);
   }
   string kind=encrypted?"protected":"SQLite";
   using(var h=new MemoryHistoryStore())using(var p=Open(h,801))
   {
    p.Configure(new());h.Add(Note("session only"));h.Add(Note("pin"));h.TogglePin(h.Entries[0].Id);
    var keep=h.CreateCollection("saved");h.Add(Note("member"));h.SetCollectionMembership(h.Entries[0].Id,keep.Id,true);
    if(encrypted)p.EnableProtection(password.ToCharArray(),EncryptedHistoryStore.NewRecoveryKey());
   }
   using(var h=new MemoryHistoryStore())using(var p=Open(h,801))
   {p.Configure(new());Check(h.Entries.Count==3,"Repeated launch with the same startup event retains "+kind+" history");}
   using(var h=new MemoryHistoryStore())using(var p=Open(h,null))
   {p.Configure(new());Check(!p.IsActive&&h.Entries.Count==0&&p.Error=="HistoryBootSessionUnavailable","Unavailable startup event leaves the "+kind+" archive untouched");}
   using(var h=new MemoryHistoryStore())using(var p=Open(h,801))
   {p.Configure(new());Check(h.Entries.Count==3,"Restoring event access in the same boot recovers "+kind+" history");}
   using(var h=new MemoryHistoryStore())using(var p=Open(h,942))
   {
    p.Configure(new());
    Check(h.Entries.Select(e=>e.Text).ToHashSet().SetEquals(["pin","member"])&&h.Collections.Count==1,"Hybrid boot with unchanged GUID and counter expires only ordinary "+kind+" records");
    h.Add(Note("after power-on"));
   }
   using(var h=new MemoryHistoryStore())using(var p=Open(h,942))
   {p.Configure(new());Check(h.Entries.Any(e=>e.Text=="after power-on"),"New "+kind+" entries survive relaunch after hybrid startup");}
  }
  string oldRoot=Root();
  HistoryPersistence PreviouslyPublished(MemoryHistoryStore h,long startupEvent)=>new(h,oldRoot,ClipboardPayloadValidator.TryValidateAndDescribe,()=>bootA,()=>126,startupEvent:()=>startupEvent);
  using(var h=new MemoryHistoryStore())using(var p=PreviouslyPublished(h,501)){p.Configure(new());h.Add(Note("existing unmarked history"));}
  using(var db=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder{DataSource=System.IO.Path.Combine(oldRoot,"Data","history.db"),Pooling=false}.ToString()))
  {
   db.Open();using var cmd=db.CreateCommand();cmd.CommandText="ALTER TABLE session_state DROP COLUMN startup_event; PRAGMA user_version=5;";cmd.ExecuteNonQuery();
  }
  using(var h=new MemoryHistoryStore())using(var p=PreviouslyPublished(h,504)){p.Configure(new());Check(h.Entries.Count==1,"Upgrade from schema 5 establishes the event baseline without expiring ordinary history");}
  using(var h=new MemoryHistoryStore())using(var p=PreviouslyPublished(h,506)){p.Configure(new());Check(h.Entries.Count==0,"First subsequent hybrid startup expires migrated session history");}
  string promotedRoot=Root();
  using(var h=new MemoryHistoryStore())using(var p=new HistoryPersistence(h,promotedRoot,ClipboardPayloadValidator.TryValidateAndDescribe,()=>bootA)){p.Configure(new());h.Add(Note("promote current boot"));p.Configure(week);}
  using(var h=new MemoryHistoryStore())using(var p=new HistoryPersistence(h,promotedRoot,ClipboardPayloadValidator.TryValidateAndDescribe,()=>bootB)){p.Configure(week);Check(h.Entries.Count==1,"Switching to day retention preserves the current ordinary history");}
  string calendarRoot=Root();var calendarStore=new SQLiteHistoryStore(System.IO.Path.Combine(calendarRoot,"Data"));System.IO.Directory.CreateDirectory(System.IO.Path.Combine(calendarRoot,"Data"));calendarStore.Load();
  using(var h=new MemoryHistoryStore()){h.Add(Note("A previous calendar day in the same boot"));var archive=h.ExportArchive(h.Entries.Select(x=>x.Id).ToHashSet(),true,-1);calendarStore.Save(archive with{BootSessionId=bootA,Entries=archive.Entries.Select(x=>x with{CreatedUtc=DateTimeOffset.UtcNow.AddDays(-2)}).ToArray()});}
  using(var h=new MemoryHistoryStore())using(var p=new HistoryPersistence(h,calendarRoot,ClipboardPayloadValidator.TryValidateAndDescribe,()=>bootA)){p.Configure(new());Check(h.Entries.Count==1,"Midnight or a later calendar day does not clear the same Windows boot");}
  string concurrentRoot=Root();
  using(var h=new MemoryHistoryStore())using(var p=new HistoryPersistence(h,concurrentRoot,ClipboardPayloadValidator.TryValidateAndDescribe,()=>bootA))
  {
   p.Configure(new());h.Add(Note("Saved before write contention"));await p.FlushAsync();
   using(var db=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder{DataSource=System.IO.Path.Combine(concurrentRoot,"Data","history.db"),Pooling=false}.ToString()))
   {
    db.Open();using var transaction=db.BeginTransaction(deferred:false);h.Add(Note("Waiting for locked database"));await Task.Delay(350);
    var watch=Stopwatch.StartNew();h.Add(Note("Capture remains responsive during save"));double captureMs=watch.Elapsed.TotalMilliseconds;
    Check(captureMs<100,"A busy disk transaction does not hold the capture/UI lock");transaction.Rollback();
   }
   await p.FlushAsync();Check(new SQLiteHistoryStore(System.IO.Path.Combine(concurrentRoot,"Data")).Load().Archive?.Entries.Count==3,"Captures during an in-flight save are included in the next committed snapshot");
  }
  string quietRoot=Root();
  using(var h=new MemoryHistoryStore())
  {
   var p=new HistoryPersistence(h,quietRoot,ClipboardPayloadValidator.TryValidateAndDescribe,()=>bootA);p.Configure(new());h.Add(Note("Already durable quiet fixture"));await p.FlushAsync();
   static ulong WriteCount(){using var process=Process.GetCurrentProcess();if(!GetPersistenceIoCounters(process.Handle,out var io))throw new Exception("IO accounting unavailable");return io.WriteBytes;}
   ulong beforeCosmetic=WriteCount();p.Configure(new AppSettings{Accent="#23CE6B",Theme="Light"});await p.FlushAsync();ulong cosmetic=WriteCount()-beforeCosmetic;
   Check(cosmetic==0,"Appearance changes do not schedule another history write");
   ulong beforeExit=WriteCount();p.Dispose();ulong exit=WriteCount()-beforeExit;
   Check(exit==0,"Exiting after a successful save performs no redundant history write");
  }
  Check(WindowsBootSession.Current is {} native&&native!=Guid.Empty&&WindowsBootSession.Current==native,"Native Windows boot identity is available and stable in this process");
 }

 [StructLayout(LayoutKind.Sequential)]private struct PersistenceIo{public ulong ReadOps,WriteOps,OtherOps,ReadBytes,WriteBytes,OtherBytes;}
 [DllImport("kernel32.dll",EntryPoint="GetProcessIoCounters")][return:MarshalAs(UnmanagedType.Bool)]private static extern bool GetPersistenceIoCounters(nint process,out PersistenceIo counters);

 private static async Task CheckNavigationRecovery(App app)
 {
  void Check(bool value,string label){if(!value)throw new Exception(label);Console.WriteLine("PASS "+label);}
  app.ShowLibrary();var library=app.Windows.OfType<LibraryWindow>().Single();library.Activate();
  for(int i=0;i<450;i++)app.History.Add(new((uint)(50000+i),null,new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes("Navigation fixture "+i+"\0")}}));
  var quick=new QuickWindow(false){DataContext=library.DataContext,AllowClose=true};quick.Show();await Task.Delay(120);quick.UpdateLayout();
  var list=(ListBox)quick.FindName("HistoryList");var navigation=typeof(QuickWindow).GetField("_navigation",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(quick)!;var type=navigation.GetType();
  var ready=(TaskCompletionSource<Dispatcher>)type.GetField("_worker",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(navigation)!;var worker=await ready.Task;await worker.InvokeAsync(()=>{});
  Check(worker.Thread.ManagedThreadId!=Environment.CurrentManagedThreadId&&(bool)type.GetProperty("IsAttached")!.GetValue(navigation)!,"Native navigation is registered on its own message thread");
  var callback=type.GetMethod("Keyboard",BindingFlags.NonPublic|BindingFlags.Instance)!;var held=(HashSet<uint>)type.GetField("_held",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(navigation)!;
  nint data=Marshal.AllocHGlobal(24);Marshal.WriteInt32(data,0x28);
  try
  {
   int initial=list.SelectedIndex;
   using var entered=new ManualResetEventSlim();using var allow=new ManualResetEventSlim();
   var call=Task.Run(()=>worker.Invoke(()=>{entered.Set();allow.Wait();var watch=Stopwatch.StartNew();var down=(nint)callback.Invoke(navigation,[0,(nint)0x100,data])!;var up=(nint)callback.Invoke(navigation,[0,(nint)0x101,data])!;return (down,up,watch.Elapsed.TotalMilliseconds);}));
   if(!entered.Wait(TimeSpan.FromSeconds(2)))throw new Exception("Hook thread unavailable");allow.Set();Thread.Sleep(1300);
   var observed=await call;await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);quick.UpdateLayout();
   Check(observed.down==1&&observed.up==1&&observed.TotalMilliseconds<100,"Hook callback remains responsive during a 1.3-second UI stall");
   Check(list.SelectedIndex==initial+1&&!quick.IsActive,"Queued arrow moves one card after UI recovery without activating Quick View");
   await worker.InvokeAsync(()=>held.Add(0x28));quick.Hide();quick.Show();await Task.Delay(100);await worker.InvokeAsync(()=>{});
   Check(await worker.InvokeAsync(()=>held.Count==0)&&(bool)type.GetProperty("IsAttached")!.GetValue(navigation)!,"Reopening replaces the hook and clears a missing-key-up state");
   var contextField=type.GetField("_context",BindingFlags.NonPublic|BindingFlags.Instance)!;
   var originalContext=contextField.GetValue(navigation)!;
   var mismatch=Activator.CreateInstance(originalContext.GetType(),(nint)(-42),false)!;
   var suspended=await worker.InvokeAsync(()=>{contextField.SetValue(navigation,mismatch);var lost=(nint)callback.Invoke(navigation,[0,(nint)0x100,data])!;contextField.SetValue(navigation,originalContext);var restored=(nint)callback.Invoke(navigation,[0,(nint)0x100,data])!;return(lost,restored);});
   Check(suspended.restored==0,"Foreground mismatch suspends arrows rather than routing them into another app");
   await worker.InvokeAsync(()=>type.GetMethod("ForegroundChanged",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(navigation,[(nint)0,(uint)3,GetForegroundWindow(),0,0,(uint)0,(uint)0]));
   var recovered=await worker.InvokeAsync(()=>{var down=(nint)callback.Invoke(navigation,[0,(nint)0x100,data])!;callback.Invoke(navigation,[0,(nint)0x101,data]);return down;});
   Check(recovered==1&&(bool)type.GetProperty("IsAttached")!.GetValue(navigation)!,"Returning to the original foreground restores navigation without restarting or reopening Quick");
   quick.Hide();quick.Show();await Task.Delay(100);await worker.InvokeAsync(()=>{});
   for(int i=0;i<40;i++){await worker.InvokeAsync(()=>{callback.Invoke(navigation,[0,(nint)0x100,data]);callback.Invoke(navigation,[0,(nint)0x101,data]);});await Dispatcher.Yield(DispatcherPriority.Input);}
   Check(list.SelectedIndex>=40,"Arrow navigation continues across a large history");
  }
  finally{Marshal.FreeHGlobal(data);quick.Close();await Task.Delay(50);}
  Check(!(bool)type.GetProperty("IsAttached")!.GetValue(navigation)!,"Closing Quick View removes the navigation registration");
 }
}
