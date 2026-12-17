using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Lethen.Windows;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if(args.Contains("--paste-state-only"))return PasteStateChecks.Run();
        if(args.Contains("--print-screen-gesture-only"))
        {
            try{TestPrintScreenGesture();return 0;}
            catch(Exception ex){Console.Error.WriteLine("FAIL: "+ex.Message);return 1;}
        }
        if (args.Contains("--signal"))
        {
            using var secondary = new SingleInstance();
            return !secondary.IsPrimary && secondary.SignalPrimary() ? 0 : 2;
        }
        if (args.Length != 1 || !File.Exists(args[0]))
        {
            Console.Error.WriteLine("Usage: Lethen.Windows.Tests <path-to-Lethen.ico>");
            return 2;
        }
        try
        {
            TestHotkeyTransactionAndTray(args[0]);
            TestSingleInstanceSignal();
            TestPlacement();
            TestAutostartInputValidation();
            Console.WriteLine("PASS: Windows checks (4 groups). No Clipboard access, no registry changes.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("FAIL: " + ex.Message);
            return 1;
        }
    }

    private static void TestPrintScreenGesture()
    {
        var key=new NativeShell.PrintScreenGesture();
        Require(key.Update(false,false)==(true,false)&&key.Update(false,false)==(true,false),
            "Bare Print Screen press and auto-repeat are consumed");
        Require(key.Update(true,false)==(true,true),"Bare Print Screen activates once on release");
        Require(key.Update(false,true)==(false,false)&&key.Update(true,false)==(false,false),
            "A modified Print Screen gesture passes through even if the modifier is released first");
        Require(key.Update(true,true)==(false,false)&&key.Update(true,false)==(true,true),
            "Release-only hardware input still distinguishes modified and bare Print Screen");
        Console.WriteLine("PASS: Print Screen gesture checks. No injected keys or Clipboard access.");
    }

    private static void TestHotkeyTransactionAndTray(string iconPath)
    {
        using var first = new NativeShell(iconPath);
        using var second = new NativeShell(iconPath);
        using var probe = new NativeShell(iconPath);
        Require(first.TrySetHotkey(7, 0x87, out int firstError), "Synthetic Ctrl+Alt+Shift+F24 unavailable: " + firstError);
        Require(second.TrySetHotkey(7, 0x86, out int secondError), "Synthetic Ctrl+Alt+Shift+F23 unavailable: " + secondError);
        Require(!second.TrySetHotkey(7, 0x87, out int conflict) && conflict != 0, "Duplicate shortcut must report conflict.");
        Require(!probe.TrySetHotkey(7, 0x86, out _), "Failed replacement must retain the second shortcut.");
        Require(!second.TrySetHotkey(16, 0x56, out _), "Unsupported modifier bit must be rejected.");
        bool trayInitiallyAvailable = first.IsTrayAvailable;
        uint taskbarCreated = RegisterWindowMessage("TaskbarCreated");
        Require(taskbarCreated != 0, "TaskbarCreated registration failed.");
        // Own HWND only. This is callback simulation, NOT a real Explorer restart.
        SendMessage(first.Handle, taskbarCreated, 0, 0);
        Require(!trayInitiallyAvailable || first.IsTrayAvailable, "Simulated taskbar message lost an available icon.");
        Console.WriteLine("INFO: Initial notification icon available = " + trayInitiallyAvailable);
        first.Dispose();
        Require(probe.TrySetHotkey(7, 0x87, out _), "Dispose must release the shortcut.");
        second.Dispose();
        Require(probe.TrySetHotkey(7, 0x86, out _), "Second Dispose must release its prior shortcut.");
        Console.WriteLine("PASS: hotkey conflict, transactional retention, release, tray message handling.");
    }

    private static void TestSingleInstanceSignal()
    {
        using var primary = new SingleInstance();
        Require(primary.IsPrimary, "Close the running Lethen app before the singleton integration check.");
        bool received = false;
        primary.ActivationRequested += () => received = true;
        string processPath = Environment.ProcessPath ?? throw new InvalidOperationException("No host process path.");
        var start = new ProcessStartInfo(processPath) { UseShellExecute = false, CreateNoWindow = true };
        if (string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(Assembly.GetExecutingAssembly().Location);
        start.ArgumentList.Add("--signal");
        using var child = Process.Start(start) ?? throw new InvalidOperationException("Could not start test signal process.");
        PumpUntil(() => received && child.HasExited, TimeSpan.FromSeconds(5));
        Require(received && child.HasExited && child.ExitCode == 0, "Secondary process did not activate the primary instance.");
        Console.WriteLine("PASS: scoped second process and activation signal.");
    }

    private static void TestPlacement()
    {
        var window = new Window { Width = 380, Height = 520, Left = 100000, Top = 100000, ShowInTaskbar = false };
        try
        {
            WindowPlacement.ClampToWorkArea(window);
            nint handle = new WindowInteropHelper(window).EnsureHandle();
            var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
            Require(GetMonitorInfo(MonitorFromWindow(handle, 2), ref info), "Monitor unavailable.");
            Require(GetWindowRect(handle, out var bounds), "Window bounds unavailable.");
            Require(bounds.Left >= info.Work.Left && bounds.Top >= info.Work.Top &&
                bounds.Right <= info.Work.Right && bounds.Bottom <= info.Work.Bottom, "Window escaped the work area.");
        }
        finally { window.Close(); }
        Console.WriteLine("PASS: offscreen window clamped to current work area.");
    }

    private static void TestAutostartInputValidation()
    {
        // Constructor-only checks. Never calls Enable or Disable.
        _ = new AutostartService(@"C:\Example folder\Lethen.exe");
        bool rejected = false;
        try { _ = new AutostartService("C:\\" + new string('x', 260) + ".exe"); }
        catch (ArgumentException) { rejected = true; }
        Require(rejected, "Overlength Run command must be rejected.");
        Console.WriteLine("PASS: autostart command input validation, no registry mutation.");
    }

    private static void PumpUntil(Func<bool> completed, TimeSpan timeout)
    {
        var frame = new DispatcherFrame();
        var watch = Stopwatch.StartNew();
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(10) };
        timer.Tick += (_, _) => { if (completed() || watch.Elapsed >= timeout) frame.Continue = false; };
        timer.Start();
        try { Dispatcher.PushFrame(frame); }
        finally { timer.Stop(); }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RectNative { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public uint Size; public RectNative Monitor, Work; public uint Flags; }
    [DllImport("user32.dll", EntryPoint = "RegisterWindowMessageW", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint hwnd, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint hwnd, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint hwnd, out RectNative bounds);
}

