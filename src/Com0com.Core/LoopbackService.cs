using System.ComponentModel;
using System.Runtime.InteropServices;
using static Com0com.Core.Native.LoopbackNative;

namespace Com0com.Core;

public enum ServiceState { NotInstalled, Stopped, StartPending, StopPending, Running, Other }

/// <summary>
/// The Windows service that runs <see cref="LoopbackEcho"/>: "setupcn loopback service-run", automatic start,
/// LocalSystem, restarted on failure. Control functions throw <see cref="Win32Exception"/> on failure.
/// </summary>
public static class LoopbackService
{
    public const string Name = Product.Name + "Loopback";
    public const string DisplayName = Product.Name + " Loopback";
    public const string Description = "Echoes the data of the " + Product.Name + " loopback ports (setupcn loopback).";
    public const string RunArgument = "service-run";

    /// <summary>The service of the earlier version (NewVirtualCOMPair); replaced by <see cref="Install"/>.</summary>
    public const string LegacyName = Product.LegacyName + "Loopback";

    public static string CommandLine(string exePath) => $"\"{exePath}\" loopback {RunArgument}";

    /// <summary>Log file of the service (%ProgramData%\NewVirtualSerial\loopback.log).</summary>
    public static string LogPath => Path.Combine(Product.DataDirectory, "loopback.log");

    private static IntPtr OpenManager(uint access)
    {
        var scm = OpenSCManagerW(null, null, access);
        if (scm == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "OpenSCManager");
        return scm;
    }

    /// <summary>Opens the service; zero when it isn't installed.</summary>
    private static IntPtr Open(IntPtr scm, uint access, string name = Name)
    {
        var svc = OpenServiceW(scm, name, access);
        if (svc == IntPtr.Zero)
        {
            int err = Marshal.GetLastWin32Error();
            if (err == ERROR_SERVICE_DOES_NOT_EXIST) return IntPtr.Zero;
            throw new Win32Exception(err, "OpenService");
        }
        return svc;
    }

    /// <summary>
    /// The service, or until it is installed under the new name the one of the earlier version, so that its state
    /// is shown and it can be started and stopped (Install replaces it).
    /// </summary>
    private static IntPtr OpenCurrent(IntPtr scm, uint access)
    {
        var svc = Open(scm, access);
        return svc != IntPtr.Zero ? svc : Open(scm, access, LegacyName);
    }

    private static ServiceState Map(uint state) => state switch
    {
        SERVICE_STOPPED => ServiceState.Stopped,
        SERVICE_START_PENDING => ServiceState.StartPending,
        SERVICE_STOP_PENDING => ServiceState.StopPending,
        SERVICE_RUNNING => ServiceState.Running,
        _ => ServiceState.Other,
    };

    private static ServiceState Query(IntPtr svc) =>
        QueryServiceStatus(svc, out var st) ? Map(st.dwCurrentState) : ServiceState.Other;

    public static ServiceState Query()
    {
        try
        {
            var scm = OpenManager(SC_MANAGER_CONNECT);
            try
            {
                var svc = OpenCurrent(scm, SERVICE_QUERY_STATUS);
                if (svc == IntPtr.Zero) return ServiceState.NotInstalled;
                try { return Query(svc); }
                finally { CloseServiceHandle(svc); }
            }
            finally { CloseServiceHandle(scm); }
        }
        catch (Win32Exception)
        {
            return ServiceState.Other;
        }
    }

    /// <summary>
    /// Creates the service (or points an existing one to <paramref name="exePath"/>). The service of the earlier
    /// version (NewVirtualCOMPairLoopback) is removed first, and with it the old registry key it read.
    /// </summary>
    public static void Install(string exePath)
    {
        Product.MigrateRegistry();
        Remove(LegacyName);
        Product.DeleteLegacyRegistry();
        var scm = OpenManager(SC_MANAGER_CONNECT | SC_MANAGER_CREATE_SERVICE);
        try
        {
            string cmd = CommandLine(exePath);
            var svc = Open(scm, SERVICE_ALL_ACCESS);
            if (svc == IntPtr.Zero)
            {
                svc = CreateServiceW(scm, Name, DisplayName, SERVICE_ALL_ACCESS, SERVICE_WIN32_OWN_PROCESS,
                    SERVICE_AUTO_START, SERVICE_ERROR_NORMAL, cmd, null, IntPtr.Zero, null, null, null);
                if (svc == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateService");
            }
            else if (!ChangeServiceConfigW(svc, SERVICE_WIN32_OWN_PROCESS, SERVICE_AUTO_START, SERVICE_ERROR_NORMAL,
                         cmd, null, IntPtr.Zero, null, null, null, DisplayName))
            {
                int err = Marshal.GetLastWin32Error();
                CloseServiceHandle(svc);
                throw new Win32Exception(err, "ChangeServiceConfig");
            }
            try
            {
                SetDescriptionAndRecovery(svc);
            }
            finally
            {
                CloseServiceHandle(svc);
            }
        }
        finally
        {
            CloseServiceHandle(scm);
        }
    }

    private static unsafe void SetDescriptionAndRecovery(IntPtr svc)
    {
        var text = Marshal.StringToHGlobalUni(Description);
        try
        {
            var d = new SERVICE_DESCRIPTIONW { lpDescription = text };
            ChangeServiceConfig2W(svc, SERVICE_CONFIG_DESCRIPTION, (IntPtr)(&d));
        }
        finally
        {
            Marshal.FreeHGlobal(text);
        }

        // Restart after 5 s on the first two failures, then give up until the counter resets (1 day).
        var actions = stackalloc SC_ACTION[3];
        actions[0] = new SC_ACTION { Type = 1, Delay = 5000 };
        actions[1] = new SC_ACTION { Type = 1, Delay = 5000 };
        actions[2] = new SC_ACTION { Type = 0, Delay = 0 };
        var fa = new SERVICE_FAILURE_ACTIONSW { dwResetPeriod = 86400, cActions = 3, lpsaActions = (IntPtr)actions };
        ChangeServiceConfig2W(svc, SERVICE_CONFIG_FAILURE_ACTIONS, (IntPtr)(&fa));
    }

    /// <summary>
    /// Stops and deletes the service, and the one of the earlier version if it is still there. Returns false if
    /// neither was installed.
    /// </summary>
    public static bool Uninstall()
    {
        bool removed = Remove(Name);
        return Remove(LegacyName) || removed;
    }

    private static bool Remove(string name)
    {
        var scm = OpenManager(SC_MANAGER_CONNECT);
        try
        {
            var svc = Open(scm, SERVICE_STOP | SERVICE_QUERY_STATUS | DELETE, name);
            if (svc == IntPtr.Zero) return false;
            try
            {
                StopAndWait(svc);
                if (!DeleteService(svc))
                {
                    int err = Marshal.GetLastWin32Error();
                    if (err != ERROR_SERVICE_MARKED_FOR_DELETE) throw new Win32Exception(err, "DeleteService");
                }
                return true;
            }
            finally
            {
                CloseServiceHandle(svc);
            }
        }
        finally
        {
            CloseServiceHandle(scm);
        }
    }

    /// <summary>Starts the service and waits (up to 10 s) until it runs.</summary>
    public static void Start()
    {
        var scm = OpenManager(SC_MANAGER_CONNECT);
        try
        {
            var svc = OpenCurrent(scm, SERVICE_START | SERVICE_QUERY_STATUS);
            if (svc == IntPtr.Zero) throw new Win32Exception(ERROR_SERVICE_DOES_NOT_EXIST, "The loopback service is not installed");
            try
            {
                if (!StartServiceW(svc, 0, IntPtr.Zero))
                {
                    int err = Marshal.GetLastWin32Error();
                    if (err != ERROR_SERVICE_ALREADY_RUNNING) throw new Win32Exception(err, "StartService");
                }
                Wait(svc, ServiceState.Running);
            }
            finally
            {
                CloseServiceHandle(svc);
            }
        }
        finally
        {
            CloseServiceHandle(scm);
        }
    }

    public static void Stop()
    {
        var scm = OpenManager(SC_MANAGER_CONNECT);
        try
        {
            var svc = OpenCurrent(scm, SERVICE_STOP | SERVICE_QUERY_STATUS);
            if (svc == IntPtr.Zero) return;
            try { StopAndWait(svc); }
            finally { CloseServiceHandle(svc); }
        }
        finally
        {
            CloseServiceHandle(scm);
        }
    }

    private static void StopAndWait(IntPtr svc)
    {
        if (Query(svc) == ServiceState.Stopped) return;
        if (!ControlService(svc, SERVICE_CONTROL_STOP, out _))
        {
            int err = Marshal.GetLastWin32Error();
            if (err != ERROR_SERVICE_NOT_ACTIVE) throw new Win32Exception(err, "ControlService(STOP)");
        }
        Wait(svc, ServiceState.Stopped);
    }

    private static void Wait(IntPtr svc, ServiceState wanted)
    {
        var until = DateTime.UtcNow.AddSeconds(10);
        while (Query(svc) != wanted)
        {
            if (DateTime.UtcNow > until)
                throw new Win32Exception(1053 /* ERROR_SERVICE_REQUEST_TIMEOUT */, $"The loopback service is not {wanted.ToString().ToLowerInvariant()}");
            Thread.Sleep(200);
        }
    }

    // ------------------------------------------------------------------ service process

    private static IntPtr _statusHandle;
    private static SERVICE_STATUS _status;
    private static CancellationTokenSource? _cancel;
    private static LoopbackEcho? _echo;
    private static FileLog? _log;

    /// <summary>
    /// Entry point when started by the service manager. Returns false (ERROR_FAILED_SERVICE_CONTROLLER_CONNECT)
    /// when the process wasn't started as a service.
    /// </summary>
    public static unsafe bool RunAsService()
    {
        var name = Marshal.StringToHGlobalUni(Name);
        try
        {
            var table = stackalloc SERVICE_TABLE_ENTRYW[2];
            table[0] = new SERVICE_TABLE_ENTRYW
            {
                lpServiceName = name,
                lpServiceProc = (IntPtr)(delegate* unmanaged<uint, IntPtr, void>)&ServiceMain,
            };
            table[1] = default;
            return StartServiceCtrlDispatcherW(table);
        }
        finally
        {
            Marshal.FreeHGlobal(name);
        }
    }

    [UnmanagedCallersOnly]
    private static unsafe void ServiceMain(uint argc, IntPtr argv)
    {
        try
        {
            _statusHandle = RegisterServiceCtrlHandlerExW(Name,
                (IntPtr)(delegate* unmanaged<uint, uint, IntPtr, IntPtr, uint>)&Handler, IntPtr.Zero);
            if (_statusHandle == IntPtr.Zero) return;

            _status = new SERVICE_STATUS { dwServiceType = SERVICE_WIN32_OWN_PROCESS };
            SetState(SERVICE_START_PENDING, 0);

            _log = new FileLog(LogPath);
            _cancel = new CancellationTokenSource();
            _echo = new LoopbackEcho(_log.Write)
            {
                RegisterNotification = RegisterHandle,
                UnregisterNotification = n => UnregisterDeviceNotification(n),
            };
            SetState(SERVICE_RUNNING, SERVICE_ACCEPT_STOP | SERVICE_ACCEPT_SHUTDOWN);
            _echo.Run(_cancel.Token);
        }
        catch (Exception e)
        {
            _log?.Write("ERROR: " + e);
            _status.dwWin32ExitCode = 1;
        }
        SetState(SERVICE_STOPPED, 0);
    }

    [UnmanagedCallersOnly]
    private static uint Handler(uint control, uint eventType, IntPtr eventData, IntPtr context)
    {
        try
        {
            switch (control)
            {
                case SERVICE_CONTROL_STOP or SERVICE_CONTROL_SHUTDOWN:
                    SetState(SERVICE_STOP_PENDING, 0);
                    _cancel?.Cancel();
                    return 0;
                case SERVICE_CONTROL_INTERROGATE:
                    return 0;
                case SERVICE_CONTROL_DEVICEEVENT:
                    // DEV_BROADCAST_HANDLE: dbch_devicetype at 4, dbch_hdevnotify at 24 (x64).
                    if (_echo != null && eventData != IntPtr.Zero && (uint)Marshal.ReadInt32(eventData, 4) == DBT_DEVTYP_HANDLE)
                    {
                        var notify = Marshal.ReadIntPtr(eventData, 24);
                        switch (eventType)
                        {
                            case DBT_DEVICEQUERYREMOVE: _echo.OnQueryRemove(notify); break;
                            case DBT_DEVICEQUERYREMOVEFAILED: _echo.OnRemoveFailed(notify); break;
                            case DBT_DEVICEREMOVEPENDING or DBT_DEVICEREMOVECOMPLETE: _echo.OnRemoved(notify); break;
                        }
                    }
                    return 0;
                default:
                    return ERROR_CALL_NOT_IMPLEMENTED;
            }
        }
        catch
        {
            return 0;
        }
    }

    private static IntPtr RegisterHandle(IntPtr handle)
    {
        var filter = new DEV_BROADCAST_HANDLE
        {
            dbch_size = (uint)Marshal.SizeOf<DEV_BROADCAST_HANDLE>(),
            dbch_devicetype = DBT_DEVTYP_HANDLE,
            dbch_handle = handle,
        };
        var n = RegisterDeviceNotificationW(_statusHandle, ref filter, DEVICE_NOTIFY_SERVICE_HANDLE);
        if (n == IntPtr.Zero) _log?.Write($"RegisterDeviceNotification: {UiExtensions.FormatError(Marshal.GetLastWin32Error())}");
        return n;
    }

    private static void SetState(uint state, uint accepted)
    {
        _status.dwCurrentState = state;
        _status.dwControlsAccepted = accepted;
        _status.dwWaitHint = state is SERVICE_START_PENDING or SERVICE_STOP_PENDING ? 5000u : 0u;
        _status.dwCheckPoint = state is SERVICE_START_PENDING or SERVICE_STOP_PENDING ? _status.dwCheckPoint + 1 : 0;
        SetServiceStatus(_statusHandle, ref _status);
    }
}

/// <summary>Small append-only log; starts over when it grows beyond 1 MB.</summary>
internal sealed class FileLog
{
    private readonly string _path;
    private readonly object _lock = new();

    public FileLog(string path)
    {
        _path = path;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (File.Exists(path) && new FileInfo(path).Length > 1024 * 1024) File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public void Write(string text)
    {
        lock (_lock)
        {
            try { File.AppendAllText(_path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {text}{Environment.NewLine}"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
