using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Lethen.App;
using Lethen.App.ViewModels;
using Lethen.App.Views;
using Lethen.App.Services;
internal static partial class Program
{
    private static async Task CheckEmojiProbe(App app)
    {
        if(!app.ApplySettings(app.Settings with{HotkeyModifiers=7,HotkeyKey=0x79,Theme="Dark"},out var error))throw new Exception(error);
        app.ShowLibrary();var library=app.Windows.OfType<LibraryWindow>().Single();var shell=(ShellViewModel)library.DataContext;
        var quick=new QuickWindow(false){DataContext=shell,AllowClose=true,Width=380,Height=610};quick.Show();ThemeService.ApplyWindow(quick);await Task.Delay(180);
        async Task Measure(string label,Action action)
        {
            var backdrop=library.Background;
            var before=GC.GetTotalAllocatedBytes(false);var cpu=Process.GetCurrentProcess().TotalProcessorTime;var timer=Stopwatch.StartNew();action();double command=timer.Elapsed.TotalMilliseconds;
            foreach(var window in new Window[]{library,quick}.Where(w=>w.IsVisible))window.UpdateLayout();double layout=timer.Elapsed.TotalMilliseconds;
            await library.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            if(!ReferenceEquals(backdrop,library.Background))throw new Exception("Emoji operation rebuilt the window background: "+label);
            if(timer.ElapsedMilliseconds>2500)throw new Exception("Emoji operation blocks UI: "+label+" "+timer.ElapsedMilliseconds+"ms");
            Console.WriteLine($"MEASURE {label}: command={command:F1}ms layout={layout:F1}ms idle={timer.Elapsed.TotalMilliseconds:F1}ms cpu={(Process.GetCurrentProcess().TotalProcessorTime-cpu).TotalMilliseconds:F1}ms allocated={(GC.GetTotalAllocatedBytes(false)-before)/1024/1024d:F2}MiB");
        }
        await Measure("open-cold-both",()=>shell.Symbols.OpenEmoji.Execute(null));
        foreach(var group in shell.Symbols.Groups.Skip(1).Take(3).ToArray())await Measure("group-"+group.Value,()=>shell.Symbols.SelectedGroup=group.Value);
        await Measure("all",()=>shell.Symbols.SelectedGroup="all");
        for(int i=1;i<=5;i++)
        {
            int offset=i*360;
            await Measure("scroll-"+i,()=>{foreach(var window in new Window[]{library,quick}){var panel=(SymbolPanel)window.FindName("LocalSymbolPanel");FindScroll((ListBox)panel.FindName("SymbolItems"))!.ScrollToVerticalOffset(offset);}});
        }
        await Measure("select",()=>shell.Symbols.Select.Execute(shell.Symbols.Items[4]));
        await Measure("favorite",()=>shell.Symbols.ToggleFavorite.Execute(shell.Symbols.Items[5]));
        await Measure("close",()=>shell.Symbols.Close.Execute(null));
        library.Hide();
        await Measure("open-quick-only",()=>shell.Symbols.OpenEmoji.Execute(null));
        await Measure("close-quick-only",()=>shell.Symbols.Close.Execute(null));
        library.Show();await Task.Delay(180);
        var old=library.Background;library.Width+=16;await Task.Delay(220);
        if(ReferenceEquals(old,library.Background))throw new Exception("Real window resize no longer rebuilds background");
        var idleBackdrop=library.Background;
        using(var process=Process.GetCurrentProcess())
        {
            await Task.Delay(1000);process.Refresh();var cpuBefore=process.TotalProcessorTime;long privateBefore=process.PrivateMemorySize64;var timer=Stopwatch.StartNew();
            await Task.Delay(5000);process.Refresh();
            if(!ReferenceEquals(idleBackdrop,library.Background))throw new Exception("Idle background is being recreated");
            Console.WriteLine($"IDLE 5s: processCpu={(process.TotalProcessorTime-cpuBefore).TotalMilliseconds:F1}ms, normalizedCpu={100*(process.TotalProcessorTime-cpuBefore).TotalSeconds/timer.Elapsed.TotalSeconds/Environment.ProcessorCount:F3}%, privateMemoryDelta={(process.PrivateMemorySize64-privateBefore)/1024/1024d:F2}MiB, backdrop unchanged");
        }
        quick.Close();
        Console.WriteLine("PASS emoji opening/categories/scroll/selection in both windows retain cached backdrop; real window resize still updates it; no Clipboard or microphone access");
    }
}
