using System.Runtime.InteropServices;
using static Com0com.Core.Native.LoopbackNative;

namespace Com0com.Core;

/// <summary>
/// The data half of the loopback ports: keeps the echo end (side B) of every registered loopback open and
/// writes back everything it reads, so that data sent on side A comes back on side A.
/// Runs in the loopback service (or in the foreground with "setupcn loopback run").
/// </summary>
public sealed class LoopbackEcho
{
    private readonly Action<string> _log;
    private readonly Dictionary<int, Worker> _workers = [];
    private readonly object _lock = new();

    public LoopbackEcho(Action<string> log) => _log = log;

    /// <summary>
    /// Registers for device events of an open port (returns the notification handle or zero).
    /// The service uses it to close the port when PnP wants to remove or restart the device.
    /// </summary>
    public Func<IntPtr, IntPtr>? RegisterNotification { get; init; }

    public Action<IntPtr>? UnregisterNotification { get; init; }

    /// <summary>Echoes until <paramref name="cancel"/> is signalled; follows registry changes every second.</summary>
    public void Run(CancellationToken cancel)
    {
        _log("Loopback echo started.");
        while (!cancel.IsCancellationRequested)
        {
            Sync();
            cancel.WaitHandle.WaitOne(1000);
        }
        lock (_lock)
        {
            foreach (var w in _workers.Values) w.RequestStop();
            foreach (var w in _workers.Values) w.Join();
            _workers.Clear();
        }
        _log("Loopback echo stopped.");
    }

    private void Sync()
    {
        HashSet<int> wanted;
        try
        {
            wanted = [.. Loopback.Registered()];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return;
        }
        lock (_lock)
        {
            foreach (int n in wanted)
            {
                if (_workers.ContainsKey(n)) continue;
                var w = new Worker(this, n);
                _workers[n] = w;
                w.Start();
            }
            foreach (int n in _workers.Keys.Where(k => !wanted.Contains(k)).ToList())
            {
                _workers[n].RequestStop();
                _workers[n].Join();
                _workers.Remove(n);
            }
        }
    }

    private Worker? Find(IntPtr notify)
    {
        if (notify == IntPtr.Zero) return null;
        lock (_lock) return _workers.Values.FirstOrDefault(x => x.Notify == notify);
    }

    /// <summary>
    /// PnP asks whether the device of notification <paramref name="notify"/> may be removed (disable, restart
    /// after a parameter change, pair removal): close the port so the operation doesn't need a reboot.
    /// </summary>
    public void OnQueryRemove(IntPtr notify) => Find(notify)?.Release(TimeSpan.FromSeconds(3));

    /// <summary>The removal was cancelled (DBT_DEVICEQUERYREMOVEFAILED): the port may be opened again.</summary>
    public void OnRemoveFailed(IntPtr notify) => Find(notify)?.Resume();

    /// <summary>The device is gone (DBT_DEVICEREMOVEPENDING / DBT_DEVICEREMOVECOMPLETE), also after a surprise removal.</summary>
    public void OnRemoved(IntPtr notify) => Find(notify)?.Gone();

    private sealed class Worker(LoopbackEcho owner, int num)
    {
        private readonly ManualResetEventSlim _closed = new(true);
        private readonly ManualResetEventSlim _resume = new(false);
        private volatile bool _stop, _release;
        private IntPtr _notify;
        private Thread? _runner;

        /// <summary>Device notification of the open (or released, not yet removed) port.</summary>
        public IntPtr Notify => Volatile.Read(ref _notify);

        public void Start()
        {
            _runner = new Thread(Loop) { IsBackground = true, Name = $"loopback {num}" };
            _runner.Start();
        }

        public void RequestStop() => _stop = true;

        public void Join() => _runner?.Join(3000);

        public void Release(TimeSpan timeout)
        {
            _resume.Reset();
            _release = true;
            _closed.Wait(timeout);
        }

        public void Resume() => _resume.Set();

        public void Gone()
        {
            _release = true; // surprise removal: stop echoing if still open
            _resume.Set();
        }

        private void Log(string text) => owner._log($"{C0C.PortId(true, num)}: {text}");

        private void Sleep(int ms)
        {
            for (int t = 0; t < ms && !_stop; t += 100) Thread.Sleep(100);
        }

        private void Loop()
        {
            int lastError = 0;
            while (!_stop)
            {
                string port = Loopback.EchoPortName(num);
                var h = CreateFileW(Loopback.DevicePath(port), GENERIC_READ | GENERIC_WRITE, 0, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
                if (h == INVALID_HANDLE_VALUE)
                {
                    int err = Marshal.GetLastWin32Error();
                    if (err != lastError) Log($"can't open {port}: {UiExtensions.FormatError(err)} (retrying)");
                    lastError = err;
                    Sleep(2000);
                    continue;
                }
                lastError = 0;

                string? reason = Configure(h);
                IntPtr notify = IntPtr.Zero;
                if (reason == null)
                {
                    notify = owner.RegisterNotification?.Invoke(h) ?? IntPtr.Zero;
                    _closed.Reset();
                    _resume.Reset();
                    Volatile.Write(ref _notify, notify);
                    Log($"echoing on {port}");
                    reason = Echo(h);
                }

                bool released = _release;
                CloseHandle(h);
                _closed.Set();
                Log($"closed {port}{(reason != null ? ": " + reason : "")}");

                if (released)
                {
                    // Don't open the port again before PnP has finished: opening it between the query-remove
                    // and the removal would block the removal (reboot required). The notification stays
                    // registered so that REMOVECOMPLETE or QUERYREMOVEFAILED tells when; 30 s at most.
                    var until = DateTime.UtcNow.AddSeconds(30);
                    while (!_stop && !_resume.Wait(100) && DateTime.UtcNow < until) { }
                    _release = false;
                }
                Volatile.Write(ref _notify, IntPtr.Zero);
                if (notify != IntPtr.Zero) owner.UnregisterNotification?.Invoke(notify);
                if (!released && !_stop) Sleep(1000);
            }
        }

        /// <summary>8N1, no flow control; reads return as soon as data arrives (or after 200 ms).</summary>
        private static string? Configure(IntPtr h)
        {
            var dcb = new DCB { DCBlength = (uint)Marshal.SizeOf<DCB>() };
            if (!GetCommState(h, ref dcb)) return "GetCommState: " + UiExtensions.FormatError(Marshal.GetLastWin32Error());
            dcb.BaudRate = 115200;
            dcb.ByteSize = 8;
            dcb.Parity = 0;
            dcb.StopBits = 0;
            dcb.Flags = DCB_BINARY | DCB_DTR_CONTROL_ENABLE | DCB_RTS_CONTROL_ENABLE;
            if (!SetCommState(h, ref dcb)) return "SetCommState: " + UiExtensions.FormatError(Marshal.GetLastWin32Error());

            var to = new COMMTIMEOUTS
            {
                ReadIntervalTimeout = MAXDWORD,
                ReadTotalTimeoutMultiplier = MAXDWORD,
                ReadTotalTimeoutConstant = 200,
                WriteTotalTimeoutConstant = 1000,
            };
            if (!SetCommTimeouts(h, ref to)) return "SetCommTimeouts: " + UiExtensions.FormatError(Marshal.GetLastWin32Error());
            return null;
        }

        private string? Echo(IntPtr h)
        {
            var buf = new byte[4096];
            while (!_stop)
            {
                if (_release) return "device removal requested";
                if (!ReadFile(h, buf, (uint)buf.Length, out uint read, IntPtr.Zero))
                    return "read: " + UiExtensions.FormatError(Marshal.GetLastWin32Error());
                if (read == 0) continue;
                // A write that times out (side A not reading) drops the rest, like a full receive buffer.
                if (!WriteFile(h, buf, read, out _, IntPtr.Zero))
                    return "write: " + UiExtensions.FormatError(Marshal.GetLastWin32Error());
            }
            return null;
        }
    }
}
