using System.Runtime.InteropServices;

namespace Lethen.Windows;

/// <summary>Bounded 16 kHz mono capture. Samples exist only in memory.</summary>
public sealed class MemoryMicrophone : IDisposable
{
    public const int MaximumSeconds = 120;
    private readonly object _gate = new();
    private readonly AutoResetEvent _ready = new(false);
    private readonly HashSet<nint> _queued = [];
    private Thread? _worker;
    private uint _error;
    private readonly List<(nint Header, nint Data)> _buffers = [];
    private readonly float[] _samples = new float[16000 * MaximumSeconds];
    private nint _device;
    private int _count;
    private float _level;
    public float Level=>Volatile.Read(ref _level);
    private bool _recording, _stopping, _disposed;
    public bool LimitReached { get { lock (_gate) return _count >= _samples.Length || _error != 0; } }
    public double Seconds { get { lock (_gate) return _count / 16000d; } }
    public static IReadOnlyList<string> Devices()
    {
        var devices = new List<string>();
        for (uint i = 0; i < waveInGetNumDevs(); i++)
            if (waveInGetDevCaps(i, out var caps, (uint)Marshal.SizeOf<DeviceCaps>()) == 0) devices.Add(caps.Name);
        return devices;
    }

    public MemoryMicrophone(string deviceName)
    {
        uint index = uint.MaxValue;
        if (!string.IsNullOrEmpty(deviceName))
        {
            bool found = false;
            for (uint i = 0; i < waveInGetNumDevs(); i++)
                if (waveInGetDevCaps(i, out var caps, (uint)Marshal.SizeOf<DeviceCaps>()) == 0 && caps.Name == deviceName)
                { index = i; found = true; break; }
            if (!found) throw new InvalidOperationException("VoiceMicrophoneMissing");
        }
        var format = new WaveFormat { FormatTag = 1, Channels = 1, SamplesPerSecond = 16000,
            AverageBytesPerSecond = 32000, BlockAlign = 2, BitsPerSample = 16 };
        Check(waveInOpen(out _device, index, ref format, _ready.SafeWaitHandle.DangerousGetHandle(), 0, 0x00050000));
        try
        {
            for (int i = 0; i < 4; i++)
            {
                nint data = Marshal.AllocHGlobal(4096);
                nint header = Marshal.AllocHGlobal(Marshal.SizeOf<WaveHeader>());
                Marshal.StructureToPtr(new WaveHeader { Data = data, Length = 4096 }, header, false);
                _buffers.Add((header, data));
                Check(waveInPrepareHeader(_device, header, (uint)Marshal.SizeOf<WaveHeader>()));
                Check(waveInAddBuffer(_device, header, (uint)Marshal.SizeOf<WaveHeader>()));
                _queued.Add(header);
            }
            lock (_gate) _recording = true;
            _worker = new Thread(PumpBuffers) { IsBackground = true, Name = "Lethen microphone memory capture" };
            _worker.Start();
            Check(waveInStart(_device));
        }
        catch { Dispose(); throw; }
    }

    private void PumpBuffers()
    {
        // WinMM signals an event. Wave API calls run on this worker rather than
        // inside a driver callback, where they can deadlock.
        while (true)
        {
            _ready.WaitOne();
            lock (_gate)
            {
                if (_disposed) return;
                if (_recording) DrainCompletedBuffers();
            }
        }
    }

    private void DrainCompletedBuffers()
    {
        foreach (var buffer in _buffers)
        {
            if (!_queued.Contains(buffer.Header)) continue;
            var header = Marshal.PtrToStructure<WaveHeader>(buffer.Header);
            if ((header.Flags & 1) == 0) continue; // WHDR_DONE
            _queued.Remove(buffer.Header);
            int count = Math.Min((int)Math.Min(header.BytesRecorded, header.Length) / 2, _samples.Length - _count);
            double power=0;
            for (int i = 0; i < count; i++){float sample=Marshal.ReadInt16(header.Data,i*2)/32768f;_samples[_count++]=sample;power+=sample*sample;}
            Volatile.Write(ref _level,count==0?0:(float)Math.Clamp(Math.Sqrt(power/count)*6,0,1));
            if (_stopping || _count == _samples.Length) continue;
            _error = waveInAddBuffer(_device, buffer.Header, (uint)Marshal.SizeOf<WaveHeader>());
            if (_error != 0) { _stopping = true; continue; }
            _queued.Add(buffer.Header);
        }
    }

    public float[] Stop()
    {
        if (_device == 0) return [];
        lock (_gate) _stopping = true;
        Check(waveInStop(_device));
        // Reset returns pending buffers, including the final partial one. The
        // worker cannot requeue after _stopping is set under the same lock.
        Check(waveInReset(_device));
        lock (_gate)
        {
            DrainCompletedBuffers();
            _recording = false;
            Check(_error);
            return _samples.AsSpan(0, _count).ToArray();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        lock (_gate) { _disposed = true; _recording = false; }
        _ready.Set();
        _worker?.Join();
        if (_device != 0)
        {
            waveInReset(_device);
            foreach (var buffer in _buffers)
                waveInUnprepareHeader(_device, buffer.Header, (uint)Marshal.SizeOf<WaveHeader>());
            waveInClose(_device);
        }
        foreach (var buffer in _buffers)
        {
            for (int i = 0; i < 4096; i++) Marshal.WriteByte(buffer.Data, i, 0);
            Marshal.FreeHGlobal(buffer.Header);
            Marshal.FreeHGlobal(buffer.Data);
        }
        _buffers.Clear();
        Array.Clear(_samples);
        _count = 0; Volatile.Write(ref _level,0);
        _device = 0;
        _ready.Dispose();
    }

    private static void Check(uint error) { if (error != 0) throw new InvalidOperationException("VoiceMicrophoneUnavailable"); }
    [StructLayout(LayoutKind.Sequential)] private struct WaveFormat
    { public ushort FormatTag, Channels; public uint SamplesPerSecond, AverageBytesPerSecond; public ushort BlockAlign, BitsPerSample, ExtraSize; }
    [StructLayout(LayoutKind.Sequential)] private struct WaveHeader
    { public nint Data; public uint Length, BytesRecorded; public nuint User; public uint Flags, Loops; public nint Next; public nuint Reserved; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct DeviceCaps
    { public ushort Manufacturer, Product; public uint DriverVersion; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Name; public uint Formats; public ushort Channels, Reserved; }
    [DllImport("winmm.dll")] private static extern uint waveInGetNumDevs();
    [DllImport("winmm.dll", EntryPoint = "waveInGetDevCapsW", CharSet = CharSet.Unicode)] private static extern uint waveInGetDevCaps(nuint device, out DeviceCaps caps, uint size);
    [DllImport("winmm.dll")] private static extern uint waveInOpen(out nint device, uint index, ref WaveFormat format, nint callback, nint instance, uint flags);
    [DllImport("winmm.dll")] private static extern uint waveInPrepareHeader(nint device, nint header, uint size);
    [DllImport("winmm.dll")] private static extern uint waveInUnprepareHeader(nint device, nint header, uint size);
    [DllImport("winmm.dll")] private static extern uint waveInAddBuffer(nint device, nint header, uint size);
    [DllImport("winmm.dll")] private static extern uint waveInStart(nint device);
    [DllImport("winmm.dll")] private static extern uint waveInStop(nint device);
    [DllImport("winmm.dll")] private static extern uint waveInReset(nint device);
    [DllImport("winmm.dll")] private static extern uint waveInClose(nint device);
}

