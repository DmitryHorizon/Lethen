using System.IO;
using System.Diagnostics.Eventing.Reader;
using System.Runtime.InteropServices;

namespace Lethen.Windows;

/// <summary>Read-only boot identity. Never substitute a wall-clock estimate: clock changes are not reboots.</summary>
public static class WindowsBootSession
{
    private static readonly Lazy<Guid?> Identity=new(Read);
    public static Guid? Current=>Identity.Value;

    public static long? ReadStartupEvent()
    {
        // Event 27 distinguishes a full/hybrid startup from a hibernation resume (type 2).
        const string filter = "*[System[Provider[@Name='Microsoft-Windows-Kernel-Boot'] and EventID=27] " +
            "and EventData[Data[@Name='BootType']=0 or Data[@Name='BootType']=1]]";
        try
        {
            var query = new EventLogQuery("System", PathType.LogName, filter) { ReverseDirection = true };
            using var reader = new EventLogReader(query) { BatchSize = 1 };
            using var record = reader.ReadEvent();
            return record?.RecordId is long id && id > 0 ? id : null;
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    public static int? ReadBootSequence()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters");
            return key?.GetValue("BootId") is int value ? value : null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return null;
        }
    }

    private static Guid? Read()
    {
        if(!OperatingSystem.IsWindows())return null;
        nint module=0;
        try
        {
            // NtQuerySystemInformation is resolved dynamically as required by Microsoft.
            // SystemBootEnvironmentInformation (90) starts with the boot GUID, followed
            // by firmware type and boot flags. A missing/changed API disables boot cleanup.
            if(!NativeLibrary.TryLoad(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"ntdll.dll"),out module)||
               !NativeLibrary.TryGetExport(module,"NtQuerySystemInformation",out var function))return null;
            var query=Marshal.GetDelegateForFunctionPointer<QuerySystemInformation>(function);
            int status=query(90,out var environment,32,out uint returned);
            return status==0&&returned==32&&environment.Identifier!=Guid.Empty?environment.Identifier:null;
        }
        catch(Exception ex)when(ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or ArgumentException){return null;}
        finally{if(module!=0)NativeLibrary.Free(module);}
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct BootEnvironment{public Guid Identifier;public uint Firmware;public uint Padding;public ulong Flags;}
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate int QuerySystemInformation(int informationClass,out BootEnvironment environment,uint length,out uint returned);
}
