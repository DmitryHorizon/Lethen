using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Lethen.App;
using Lethen.App.ViewModels;
using Lethen.App.Views;
using Lethen.Core;
using Lethen.Windows;
using Microsoft.Win32;

// Opt-in synthetic benchmark, never part of the ordinary regression run.
// App(false) owns an isolated temporary settings directory and has no Clipboard watcher.
internal static class PerformanceChecks
{
    private sealed record Distribution(int Samples, double MedianMs, double P95Ms, double MaximumMs);
    private sealed record MemorySample(double ElapsedSeconds, long WorkingSetBytes, long PrivateBytes, int Handles, int Threads);

    // Run only in a separate fresh App(false) process, never after Run/other suites.
    // This distinguishes the real application model's hidden-window baseline from
    // the separate model and graphics/cache history used by the stress run above.
    public static async Task RunFreshIdle(App app)
    {
        if (!Path.GetFullPath(app.PortableDirectory).StartsWith(Path.GetFullPath(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Idle baseline requires the isolated App(false) test directory.");
        if (app.History.Entries.Count != 0)
            throw new InvalidOperationException("Run idle baseline in a fresh process with an empty synthetic application history.");

        foreach (Window window in app.Windows) window.Hide();
        Populate(app.History, 100, 0);
        if (app.History.Entries.Count != 100) throw new Exception("Fresh idle fixture did not populate 100 records.");
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        Console.WriteLine("PERF fresh idle baseline: actual application model, 100 short synthetic notes, windows hidden; stabilizing for 60 seconds.");
        await Task.Delay(TimeSpan.FromSeconds(60));

        using var process = Process.GetCurrentProcess();
        var start = Sample(process, 0);
        var cpuBefore = process.TotalProcessorTime;
        var timer = Stopwatch.StartNew();
        var samples = new List<MemorySample>();
        for (int i = 0; i < 12; i++)
        {
            await Task.Delay(TimeSpan.FromSeconds(5));
            samples.Add(Sample(process, timer.Elapsed.TotalSeconds));
        }
        double elapsedSeconds = timer.Elapsed.TotalSeconds;
        process.Refresh();
        double cpuSeconds = (process.TotalProcessorTime - cpuBefore).TotalSeconds;
        double cpuPercent = 100 * cpuSeconds / elapsedSeconds / Environment.ProcessorCount;
        var end = Sample(process, elapsedSeconds);
        string reportPath = Path.Combine(app.PortableDirectory, "idle-baseline-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N") + ".json");
        var report = new
        {
            RecordedUtc = DateTimeOffset.UtcNow,
            Version = typeof(App).Assembly.GetName().Version?.ToString(),
            Scenario = "Fresh App(false), actual application history/model, 100 short synthetic notes, all application windows hidden; no prior latency/image/stress suites",
            Environment = new
            {
                OS = RuntimeInformation.OSDescription,
                WindowsBuild = ReadRegistry(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber"),
                WindowsRevision = ReadRegistry(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "UBR"),
                Processor = ReadRegistry(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString"),
                LogicalProcessors = Environment.ProcessorCount,
                ProcessArchitecture = RuntimeInformation.ProcessArchitecture.ToString(),
                Runtime = RuntimeInformation.FrameworkDescription,
                GCReportedTotalAvailableMemoryBytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes,
                MachineCount = 1,
                PowerMode = "not measured",
                Build = "run with Release configuration; framework-dependent App.Tests host"
            },
            Records = app.History.Entries.Count,
            StabilizationSeconds = 60,
            SampleSeconds = elapsedSeconds,
            CpuSeconds = cpuSeconds,
            CpuPercentOfAllLogicalProcessors = cpuPercent,
            Start = start,
            End = end,
            Samples = samples,
            Limitations = new[]
            {
                "Targeted fresh-process baseline after the higher post-load memory result; one run, not a replacement for the retained 5-minute post-load report.",
                "CPU sampled for only one minute after 60 seconds stabilization. The roadmap's five-minute CPU acceptance protocol is not claimed by this run.",
                "Actual application history/model and original hidden Library are used; no second model/window, synthetic PNG or previous stress workload is created.",
                "App(false) omits Clipboard watcher and real Clipboard reads/writes/capture/paste. Tray/HWND/foreground event hooks and the test host remain part of process memory and CPU.",
                "One current machine, framework-dependent test host. Packaged production baseline, second-machine behavior and power-mode effect remain unmeasured.",
                "No forced garbage collection, working-set trimming or system-setting changes. Five-second process sampling contributes a small amount of CPU overhead.",
                "Only synthetic data and an isolated temporary settings/report directory are used; no user Clipboard contents are read or written."
            }
        };
        await using (var output = new FileStream(reportPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
            await JsonSerializer.SerializeAsync(output, report, new JsonSerializerOptions { WriteIndented = true });
        Console.WriteLine($"PERF fresh idle working set={end.WorkingSetBytes / 1048576d:F1} MiB, private={end.PrivateBytes / 1048576d:F1} MiB, CPU={cpuPercent:F4}% of full CPU over {elapsedSeconds:F1} seconds");
        Console.WriteLine("PERF idle baseline report: " + reportPath);
    }

    public static async Task Run(App app)
    {
        if (!Path.GetFullPath(app.PortableDirectory).StartsWith(Path.GetFullPath(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Performance checks require the isolated App(false) test directory.");

        foreach (Window window in app.Windows) window.Hide();
        using var history = new MemoryHistoryStore();
        using var model = new ShellViewModel(history, () => { }, () => { }, () => { }, () => { },
            () => { }, () => { }, () => { }, () => { }, () => history.Clear());
        var quick = new QuickWindow(false) { DataContext = model, ShowActivated = false, AllowClose = true, Width = 380, Height = 520 };
        string reportPath = Path.Combine(app.PortableDirectory, "performance-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N") + ".json");
        var searchTrials = new List<Distribution>();
        var warmTrials = new List<Distribution>();
        var decodeTrials = new List<Distribution>();
        var populationMs = new List<double>();
        MemorySample? idleStart = null;
        MemorySample? idleEnd = null;
        double idleElapsedSeconds = 0, idleCpuSeconds = 0, normalizedCpuPercent = 0, measuredDpi = 96;
        var idleSamples = new List<MemorySample>();

        try
        {
            for (int trial = 0; trial < 3; trial++)
            {
                model.Query = "";
                history.Clear();
                var population = Stopwatch.StartNew();
                Populate(history, 500, trial);
                populationMs.Add(population.Elapsed.TotalMilliseconds);
                if (history.Entries.Count != 500) throw new Exception("Synthetic benchmark failed to populate the supported 500-record limit.");
                quick.Show(); quick.UpdateLayout(); measuredDpi = VisualTreeHelper.GetDpi(quick).PixelsPerInchX;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var list = (ListBox)quick.FindName("HistoryList");

                // Measure synchronous filtering plus a dispatcher/layout turn, not just the predicate.
                var search = new List<double>();
                for (int i = 0; i < 100; i++)
                {
                    var timer = Stopwatch.StartNew();
                    model.Query = i % 2 == 0 ? "needle" + (i % 10).ToString("00") : "synthetic benchmark";
                    await Dispatcher.Yield(DispatcherPriority.Render);
                    quick.UpdateLayout();
                    search.Add(timer.Elapsed.TotalMilliseconds);
                    if (list.Items.Count == 0) throw new Exception("Synthetic search unexpectedly returned no records.");
                }
                searchTrials.Add(Describe(search));
                model.Query = "";
                quick.Hide();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

                var warm = new List<double>();
                for (int i = 0; i < 100; i++)
                {
                    var timer = Stopwatch.StartNew();
                    quick.Show();
                    await Dispatcher.Yield(DispatcherPriority.Render);
                    quick.UpdateLayout();
                    if (!quick.IsVisible || list.Items.Count != 500 || list.ItemContainerGenerator.ContainerFromIndex(0) is null)
                        throw new Exception("Quick benchmark did not realize its visible first row.");
                    warm.Add(timer.Elapsed.TotalMilliseconds);
                    quick.Hide();
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                }
                warmTrials.Add(Describe(warm));
                Console.WriteLine($"PERF trial {trial + 1}/3: search p95={searchTrials[^1].P95Ms:F2} ms, warm show/layout p95={warmTrials[^1].P95Ms:F2} ms");
            }

            // The generated 1920x1080 image remains in memory; no image or Clipboard payload is written to disk.
            var png = MakeSyntheticPng();
            for (int trial = 0; trial < 3; trial++)
            {
                var decode = new List<double>();
                for (int i = 0; i < 30; i++)
                {
                    var timer = Stopwatch.StartNew();
                    var image = await Task.Run(() => ClipboardPayloadValidator.CreateImagePreview("PNG", png, 320));
                    if (image is null || Math.Max(image.PixelWidth, image.PixelHeight) > 320)
                        throw new Exception("Synthetic PNG preview failed or exceeded its edge bound.");
                    decode.Add(timer.Elapsed.TotalMilliseconds);
                }
                decodeTrials.Add(Describe(decode));
                Console.WriteLine($"PERF PNG trial {trial + 1}/3: p95={decodeTrials[^1].P95Ms:F2} ms");
            }

            model.Query = "";
            history.Clear();
            Populate(history, 100, 99);
            quick.Hide();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Console.WriteLine("PERF idle: 100 short synthetic notes, windows hidden; stabilizing for 60 seconds.");
            await Task.Delay(TimeSpan.FromSeconds(60));
            using var process = Process.GetCurrentProcess();
            idleStart = Sample(process, 0);
            var cpuBefore = process.TotalProcessorTime;
            var idleTimer = Stopwatch.StartNew();
            for (int i = 0; i < 60; i++)
            {
                await Task.Delay(TimeSpan.FromSeconds(5));
                idleSamples.Add(Sample(process, idleTimer.Elapsed.TotalSeconds));
                if ((i + 1) % 12 == 0) Console.WriteLine($"PERF idle sampling: {(i + 1) * 5}/300 seconds.");
            }
            idleElapsedSeconds = idleTimer.Elapsed.TotalSeconds;
            process.Refresh();
            idleCpuSeconds = (process.TotalProcessorTime - cpuBefore).TotalSeconds;
            normalizedCpuPercent = 100 * idleCpuSeconds / idleElapsedSeconds / Environment.ProcessorCount;
            idleEnd = Sample(process, idleElapsedSeconds);
        }
        finally
        {
            quick.Close();
        }

        var report = new
        {
            RecordedUtc = DateTimeOffset.UtcNow,
            Version = typeof(App).Assembly.GetName().Version?.ToString(),
            Environment = new
            {
                OS = RuntimeInformation.OSDescription,
                WindowsBuild = ReadRegistry(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "CurrentBuildNumber"),
                WindowsRevision = ReadRegistry(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion", "UBR"),
                Processor = ReadRegistry(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString"),
                LogicalProcessors = Environment.ProcessorCount,
                ProcessArchitecture = RuntimeInformation.ProcessArchitecture.ToString(),
                Runtime = RuntimeInformation.FrameworkDescription,
                GCReportedTotalAvailableMemoryBytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes,
                Dpi = measuredDpi,
                MachineCount = 1,
                PowerMode = "not measured",
                Build = "run with Release configuration; framework-dependent App.Tests host"
            },
            Population500WithLiveProjectionMs = populationMs,
            Search500IncludingLayout = searchTrials,
            WarmQuickShowAndLayout500 = warmTrials,
            Png1920x1080ToPreview320IncludingWorkerDispatch = decodeTrials,
            Idle = new
            {
                Records = 100,
                StabilizationSeconds = 60,
                SampleSeconds = idleElapsedSeconds,
                CpuSeconds = idleCpuSeconds,
                CpuPercentOfAllLogicalProcessors = normalizedCpuPercent,
                Start = idleStart,
                End = idleEnd,
                Samples = idleSamples
            },
            Limitations = new[]
            {
                "Synthetic App(false) host: no Clipboard watcher, real Clipboard reads/writes, native paste or capture measurements.",
                "Warm timing covers Window.Show, dispatcher/render/layout and realized first row; excludes real hotkey, native activation/focus transfer and compositor presentation.",
                "Test host and application tray/timers contribute to process memory/CPU; standalone packaged production idle and cold process start remain unmeasured.",
                "500 records is the supported hard limit. The roadmap's 10,000-metadata scenario is not claimed and the limit was not bypassed.",
                "PNG is a generated compressible fixture, not a representative image corpus. Decode includes Task.Run scheduling, not Clipboard event latency.",
                "One current machine only; no second-machine or power-mode result is inferred. Private test folder and JSON contain no user Clipboard payload.",
                "No forced garbage collection, process working-set trimming, or system setting changes are used. Idle sampled once for 5 minutes; latency series repeated three times."
            }
        };
        await using (var output = new FileStream(reportPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
            await JsonSerializer.SerializeAsync(output, report, new JsonSerializerOptions { WriteIndented = true });
        Console.WriteLine($"PERF idle working set={idleEnd!.WorkingSetBytes / 1048576d:F1} MiB, private={idleEnd.PrivateBytes / 1048576d:F1} MiB, CPU={normalizedCpuPercent:F4}% of full CPU");
        Console.WriteLine("PERF report: " + reportPath);
    }

    private static void Populate(MemoryHistoryStore history, int count, int trial)
    {
        for (int i = 0; i < count; i++)
        {
            string text = $"Synthetic benchmark note {trial} {i:D4}; ordinary alpha beta; needle{i % 10:D2}";
            if (!history.Add(new((uint)(i + 1), null, new Dictionary<string, byte[]> { ["UnicodeText"] = Encoding.Unicode.GetBytes(text + "\0") })))
                throw new Exception("Synthetic benchmark record was rejected.");
        }
    }

    private static MemorySample Sample(Process process, double elapsed)
    {
        process.Refresh();
        return new(elapsed, process.WorkingSet64, process.PrivateMemorySize64, process.HandleCount, process.Threads.Count);
    }

    private static Distribution Describe(List<double> values)
    {
        var sorted = values.Order().ToArray();
        return new(sorted.Length, sorted[sorted.Length / 2], sorted[Math.Clamp((int)Math.Ceiling(sorted.Length * .95) - 1, 0, sorted.Length - 1)], sorted[^1]);
    }

    private static string ReadRegistry(string path, string name)
    {
        try { using var key = Registry.LocalMachine.OpenSubKey(path); return key?.GetValue(name)?.ToString()?.Trim() ?? "unavailable"; }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return "unavailable"; }
    }

    private static byte[] MakeSyntheticPng()
    {
        var visual = new DrawingVisual();
        using (var draw = visual.RenderOpen())
        {
            draw.DrawRectangle(Brushes.SlateBlue, null, new Rect(0, 0, 1920, 1080));
            for (int i = 0; i < 12; i++) draw.DrawEllipse(i % 2 == 0 ? Brushes.LightSkyBlue : Brushes.White, null, new Point(100 + i * 150, 200 + i % 3 * 300), 90, 90);
        }
        var bitmap = new RenderTargetBitmap(1920, 1080, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = new MemoryStream();
        encoder.Save(output);
        return output.ToArray();
    }
}
