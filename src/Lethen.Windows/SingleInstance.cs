using System.Diagnostics;
using System.Security.Principal;
using System.Windows.Threading;

namespace Lethen.Windows;

/// <summary>One instance per Windows user and logon session. Signals carry no payload.</summary>
public sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly string _eventName;
    private readonly Dispatcher _dispatcher;
    private EventWaitHandle? _signal;
    private RegisteredWaitHandle? _registration;
    private volatile bool _disposed;
    public bool IsPrimary { get; }
    public event Action? ActivationRequested;

    public SingleInstance()
    {
        _dispatcher = Dispatcher.CurrentDispatcher;
        string sid = WindowsIdentity.GetCurrent().User?.Value
            ?? throw new InvalidOperationException("Current Windows user is unavailable.");
        string stem = $"Lethen.{sid}.{Process.GetCurrentProcess().SessionId}";
        // CurrentUserOnly and CurrentSessionOnly enforce scope, not merely a guessable name.
        var options = new NamedWaitHandleOptions { CurrentUserOnly = true, CurrentSessionOnly = true };
        _eventName = stem + ".Activate";
        _mutex = new Mutex(false, stem + ".Instance", options);
        try { IsPrimary = _mutex.WaitOne(0); }
        catch (AbandonedMutexException) { IsPrimary = true; }
        if (!IsPrimary) return;
        try
        {
            _signal = new EventWaitHandle(false, EventResetMode.AutoReset, _eventName, options);
            _registration = ThreadPool.RegisterWaitForSingleObject(_signal, (_, _) =>
            {
                if (!_disposed && !_dispatcher.HasShutdownStarted)
                    _dispatcher.BeginInvoke(() =>
                    {
                        if (!_disposed) ActivationRequested?.Invoke();
                    });
            }, null, Timeout.Infinite, false);
        }
        catch
        {
            _signal?.Dispose();
            _mutex.ReleaseMutex();
            _mutex.Dispose();
            throw;
        }
    }

    public bool SignalPrimary()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsPrimary) return false;
        var options = new NamedWaitHandleOptions { CurrentUserOnly = true, CurrentSessionOnly = true };
        // Primary may still be creating its event. Bounded startup retry, no idle polling.
        for (int attempt = 0; attempt < 10; attempt++)
        {
            if (EventWaitHandle.TryOpenExisting(_eventName, options, out var signal))
            {
                using (signal) return signal.Set();
            }
            Thread.Sleep(25);
        }
        return false;
    }

    public void Dispose()
    {
        _dispatcher.VerifyAccess(); // A mutex must be released on the acquiring thread.
        if (_disposed) return;
        _disposed = true;
        _registration?.Unregister(null);
        _signal?.Dispose();
        if (IsPrimary) _mutex.ReleaseMutex();
        _mutex.Dispose();
    }
}

