using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Lethen.App;
using Lethen.App.Services;
using Lethen.App.Views;
using Lethen.Core;

internal static partial class Program
{
    private static async Task CheckSessionPerformance(App app)
    {
        if(!System.IO.Path.GetFullPath(app.PortableDirectory).StartsWith(System.IO.Path.GetFullPath(System.IO.Path.GetTempPath()),StringComparison.OrdinalIgnoreCase))throw new Exception("Isolated benchmark only");
        var persistence=(HistoryPersistence)typeof(App).GetField("_persistence",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(app)!;
        foreach(Window window in app.Windows)window.Hide();
        var pulse=new List<double>();var clock=Stopwatch.StartNew();double last=clock.Elapsed.TotalMilliseconds;
        var heartbeat=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromMilliseconds(16)};
        heartbeat.Tick+=(_,_)=>{double now=clock.Elapsed.TotalMilliseconds;pulse.Add(now-last);last=now;};heartbeat.Start();
        var capture=new List<double>();var process=Process.GetCurrentProcess();var cpu=process.TotalProcessorTime;var total=Stopwatch.StartNew();
        for(int i=0;i<450;i++)
        {
            var snapshot=new ClipboardSnapshot((uint)(30000+i),null,new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes($"Synthetic performance {i}: "+new string((char)('a'+i%26),4096)+"\0")}});
            var watch=Stopwatch.StartNew();app.History.Add(snapshot);capture.Add(watch.Elapsed.TotalMilliseconds);
            if(i%30==0)await Task.Delay(1);
        }
        await persistence.FlushAsync();await Task.Delay(100);double populateMs=total.Elapsed.TotalMilliseconds;
        var library=app.Windows.OfType<LibraryWindow>().Single();var quick=new QuickWindow(false){DataContext=library.DataContext,AllowClose=true};
        var open=new List<double>();
        for(int i=0;i<12;i++){var watch=Stopwatch.StartNew();quick.Show();quick.UpdateLayout();await Dispatcher.Yield(DispatcherPriority.Render);open.Add(watch.Elapsed.TotalMilliseconds);quick.Hide();await Task.Delay(20);}
        var search=new List<double>();var model=(Lethen.App.ViewModels.ShellViewModel)quick.DataContext;
        library.Show();library.UpdateLayout();await Task.Delay(100);
        for(int i=0;i<20;i++){var watch=Stopwatch.StartNew();model.Query=i%2==0?"performance 44":"";library.UpdateLayout();await Dispatcher.Yield(DispatcherPriority.Render);search.Add(watch.Elapsed.TotalMilliseconds);}
        model.Query="";library.Hide();await Task.Delay(100);quick.Show();quick.UpdateLayout();await Task.Delay(100);
        var route=typeof(App).Assembly.GetType("Lethen.App.Services.PassiveNavigation")!.GetMethod("Route",BindingFlags.Instance|BindingFlags.NonPublic)!;
        var navigation=typeof(QuickWindow).GetField("_navigation",BindingFlags.Instance|BindingFlags.NonPublic)!.GetValue(quick)!;
        var arrows=new List<double>();
        for(int i=0;i<80;i++){var watch=Stopwatch.StartNew();route.Invoke(navigation,new object[]{(uint)0x28});quick.UpdateLayout();await Dispatcher.Yield(DispatcherPriority.Render);arrows.Add(watch.Elapsed.TotalMilliseconds);}
        quick.Hide();await Task.Delay(100);
        var saves=new List<double>();
        for(int i=0;i<8;i++){var watch=Stopwatch.StartNew();app.History.Add(new((uint)(40000+i),null,new Dictionary<string,byte[]>{{"UnicodeText",Encoding.Unicode.GetBytes("Synthetic separated save "+i+"\0")}}));await persistence.FlushAsync();saves.Add(watch.Elapsed.TotalMilliseconds);await Task.Delay(40);}
        await Task.Delay(250);heartbeat.Stop();double activeCpuMs=(process.TotalProcessorTime-cpu).TotalMilliseconds;
        await Task.Delay(10000);process.Refresh();long memory=process.PrivateMemorySize64;var idleCpu=process.TotalProcessorTime;var idle=Stopwatch.StartNew();await Task.Delay(5000);process.Refresh();double idleCpuMs=(process.TotalProcessorTime-idleCpu).TotalMilliseconds;
        var hookIdleCpu=process.TotalProcessorTime;quick.Show();await Task.Delay(250);hookIdleCpu=process.TotalProcessorTime;await Task.Delay(5000);process.Refresh();double quickIdleCpuMs=(process.TotalProcessorTime-hookIdleCpu).TotalMilliseconds;quick.Hide();
        object Dist(List<double> values){var a=values.Order().ToArray();return new{median=a[a.Length/2],p95=a[(int)((a.Length-1)*.95)],max=a[^1]};}
        string db=System.IO.Path.Combine(app.PortableDirectory,"Data","history.db");
        Console.WriteLine("SESSION_PERF "+JsonSerializer.Serialize(new{version=typeof(App).Assembly.GetName().Version?.ToString(),records=app.History.Entries.Count,payloadBytes=app.History.Entries.Sum(x=>x.ByteCount),populateMs,capture=Dist(capture),open=Dist(open.Skip(1).ToList()),search=Dist(search),arrows=Dist(arrows),save=Dist(saves),uiPulse=Dist(pulse),activeCpuMs,privateMiB=memory/1048576d,idleCpuMs,quickIdleCpuMs,databaseBytes=System.IO.File.Exists(db)?new System.IO.FileInfo(db).Length:0,storageError=persistence.Error}));
    }
}


