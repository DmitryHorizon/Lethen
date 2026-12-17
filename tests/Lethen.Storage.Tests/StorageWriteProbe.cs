using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Lethen.Core;
using Lethen.Storage;

internal static class StorageWriteProbe
{
    public static int Run()
    {
        var root=Path.Combine(Path.GetTempPath(),"Lethen-write-probe-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        var store=new SQLiteHistoryStore(root);store.Load();
        var group=new HistoryCollection(Guid.NewGuid(),"Synthetic write target");
        HistoryRecord Entry(int i)=>new(Guid.NewGuid(),DateTimeOffset.UtcNow,false,null,new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes($"Synthetic write {i}: "+new string((char)('a'+i%26),4096)+"\0")}},[]);
        var archive=new HistoryArchive(HistoryArchive.CurrentSchemaVersion,[group],Enumerable.Range(0,450).Select(Entry).ToArray()){BootSessionId=Guid.NewGuid()};
        if(!store.Save(archive).Success)throw new Exception("Fixture save failed");
        var metrics=new List<object>();var totals=new Dictionary<string,ulong>();
        void Save(string kind)
        {
            GetProcessIoCounters(Process.GetCurrentProcess().Handle,out var before);var watch=Stopwatch.StartNew();var result=store.Save(archive);double ms=watch.Elapsed.TotalMilliseconds;GetProcessIoCounters(Process.GetCurrentProcess().Handle,out var after);
            if(!result.Success)throw new Exception("Probe save: "+result.Error);
            ulong bytes=after.WriteTransferCount-before.WriteTransferCount;totals[kind]=totals.GetValueOrDefault(kind)+bytes;
            metrics.Add(new{kind,ms,writeBytes=bytes,writeOperations=after.WriteOperationCount-before.WriteOperationCount});
        }
        for(int i=0;i<12;i++){archive=archive with{Entries=new[]{Entry(1000+i)}.Concat(archive.Entries).ToArray()};Save("append");}
        for(int i=0;i<12;i++){archive=archive with{Entries=archive.Entries.Select((x,j)=>j==0?x with{IsPinned=!x.IsPinned}:x).ToArray()};Save("pin");}
        for(int i=0;i<12;i++){archive=archive with{Entries=archive.Entries.Select((x,j)=>j==0?x with{CollectionIds=x.CollectionIds.Count==0?[group.Id]:[]}:x).ToArray()};Save("membership");}
        for(int i=0;i<6;i++){archive=archive with{Entries=archive.Entries.Select((x,j)=>j==archive.Entries.Count-1?x with{Formats=new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes("Synthetic edited "+i+new string('z',4096)+"\0")}}}:x).ToArray()};Save("edit");}
        for(int i=0;i<3;i++){archive=archive with{Entries=archive.Entries.Reverse().ToArray()};Save("reorder");}
        for(int i=0;i<10;i++){archive=archive with{Entries=archive.Entries.ToArray()};Save("unchanged");}
        archive=archive with{Entries=archive.Entries.SkipLast(1).ToArray()};Save("remove");
        var loaded=new SQLiteHistoryStore(root).Load();if(loaded.Error is not null||!loaded.Archive!.Entries.Select(x=>x.Id).SequenceEqual(archive.Entries.Select(x=>x.Id)))throw new Exception("Probe restart mismatch");
        Console.WriteLine("WRITE_PERF "+JsonSerializer.Serialize(new{operations=metrics.Count,payloadBytes=archive.Entries.Sum(x=>x.Formats.Values.Sum(y=>y.LongLength)),databaseBytes=new FileInfo(Path.Combine(root,"history.db")).Length,totalWriteBytes=totals.Values.Aggregate(0UL,(a,b)=>a+b),byKind=totals,metrics}));
        return 0;
    }
    [StructLayout(LayoutKind.Sequential)]private struct IoCounters{public ulong ReadOperationCount,WriteOperationCount,OtherOperationCount,ReadTransferCount,WriteTransferCount,OtherTransferCount;}
    [DllImport("kernel32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]private static extern bool GetProcessIoCounters(nint process,out IoCounters counters);
}
