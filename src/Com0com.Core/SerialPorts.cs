using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using Com0com.Core.Native;
using static Com0com.Core.Native.NativeMethods;
using static Com0com.Core.Native.SerialNative;

namespace Com0com.Core;

public enum SerialState
{
    /// <summary>The device is plugged in / present.</summary>
    Connected,

    /// <summary>Installed before but not present now (e.g. a USB adapter that was never plugged in again).</summary>
    Hidden,

    /// <summary>A COM number logged "in use" in ComDB although no device has it; Windows won't hand it out.</summary>
    NumberOnly,
}

/// <summary>A serial port device of any driver (not com0com), or a COM number reserved without a device.</summary>
public sealed record SerialDevice(
    string? PortName,
    string Description,
    string? InstanceId,
    SerialState State,
    uint ProblemCode,
    DateTime? LastArrival,
    DateTime? LastRemoval)
{
    /// <summary>Hidden devices can be removed and unused numbers released; connected devices are left alone.</summary>
    public bool Removable => State is SerialState.Hidden or SerialState.NumberOnly;
}

/// <summary><paramref name="AfterReboot"/>: devices Windows removes at the next restart (they were in use).</summary>
public sealed record SerialCleanResult(int Removed, int Released, List<string> Failed, List<string> AfterReboot)
{
    /// <summary>Entries not touched because the operation was cancelled.</summary>
    public int Skipped { get; init; }

    public bool Cancelled => Skipped > 0;

    /// <summary>"Removed 2 hidden devices and released 2 COM numbers." and the like.</summary>
    public string Summary
    {
        get
        {
            var parts = new List<string>();
            if (Removed > 0) parts.Add(Removed == 1 ? "removed 1 hidden device" : $"removed {Removed} hidden devices");
            if (Released > 0) parts.Add(Released == 1 ? "released 1 COM number" : $"released {Released} COM numbers");
            string s = parts.Count == 0 ? "Nothing was removed." : string.Join(" and ", parts) + ".";
            s = char.ToUpperInvariant(s[0]) + s[1..];
            if (Cancelled) s = "Cancelled. " + s + $" {Skipped} left as they were.";
            return s;
        }
    }
}

/// <summary>
/// Scans the serial ports Windows knows (Ports, Modem and Multiport serial classes), including devices that are
/// not present, and removes hidden ones. Used by the new tools only.
/// </summary>
public static class SerialPorts
{
    private static readonly Guid[] Classes = [GUID_DEVCLASS_PORTS, GUID_DEVCLASS_MODEM, GUID_DEVCLASS_MULTIPORTSERIAL];

    private sealed record Raw(string InstanceId, string? PortName, string Description, bool Present, uint Problem,
        DateTime? Arrival, DateTime? Removal);

    /// <summary>
    /// All serial port devices except com0com ports (those are pairs), connected and hidden, plus COM numbers
    /// reserved in ComDB that no device uses. Sorted by COM number.
    /// </summary>
    public static List<SerialDevice> Scan(Com0comSetup setup)
    {
        var raw = Enumerate();
        var result = raw
            .Where(r => r.PortName != null && !IsCom0com(r.InstanceId)) // COM ports only (the Ports class has LPT too)
            .Select(r => new SerialDevice(r.PortName, r.Description, r.InstanceId,
                r.Present ? SerialState.Connected : SerialState.Hidden, r.Problem, r.Arrival, r.Removal))
            .ToList();

        var used = UsedNames(setup, raw);
        foreach (int n in setup.ComDbInUse() ?? [])
        {
            string name = "COM" + (n + 1);
            if (!used.Contains(name))
                result.Add(new SerialDevice(name, "Reserved in the COM port database, no device", null,
                    SerialState.NumberOnly, 0, null, null));
        }

        result.Sort((x, y) =>
        {
            int a = ComDbNum(x.PortName), b = ComDbNum(y.PortName);
            if (a != b) return (a == 0 ? int.MaxValue : a).CompareTo(b == 0 ? int.MaxValue : b);
            return string.Compare(x.Description, y.Description, StringComparison.OrdinalIgnoreCase);
        });
        return result;
    }

    private static int ComDbNum(string? name) => ComDb.NameToNum(name);

    private static bool IsCom0com(string instanceId) =>
        instanceId.StartsWith(@"COM0COM\", StringComparison.OrdinalIgnoreCase) ||
        instanceId.StartsWith(@"ROOT\COM0COM\", StringComparison.OrdinalIgnoreCase);

    /// <summary>COM names in use by any device (present or not), com0com port or DOS device name.</summary>
    private static HashSet<string> UsedNames(Com0comSetup setup, List<Raw> raw)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in raw)
            if (r.PortName != null) used.Add(r.PortName);
        foreach (var p in setup.ListPairs())
            foreach (var port in new[] { p.A, p.B })
            {
                used.Add(port.Parameters.PortName);
                if (port.Parameters.RealPortName.Length > 0) used.Add(port.Parameters.RealPortName);
            }
        foreach (var dos in DosDeviceNames()) used.Add(dos);
        foreach (var name in AnyDeviceComNames()) used.Add(name);
        try
        {
            using var map = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM");
            foreach (var v in map?.GetValueNames() ?? [])
                if (map!.GetValue(v) is string name) used.Add(name);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
        }
        return used;
    }

    /// <summary>
    /// COM names in the registry keys of every device of any class, present or not: some drivers (virtual
    /// serial port software, modems) keep their number in ComDB while their device is stopped or unplugged, and
    /// those numbers must never be treated as unused.
    /// </summary>
    private static HashSet<string> AnyDeviceComNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        IntPtr set = NativeMethods.SetupDiGetClassDevsW(IntPtr.Zero, null, IntPtr.Zero, DIGCF_ALLCLASSES);
        if (set == INVALID_HANDLE_VALUE) return names;
        try
        {
            var data = SP_DEVINFO_DATA.Create();
            for (uint i = 0; SetupDiEnumDeviceInfo(set, i, ref data); i++)
                foreach (uint keyType in new[] { DIREG_DEV, DIREG_DRV })
                {
                    IntPtr h = SetupDiOpenDevRegKey(set, ref data, DICS_FLAG_GLOBAL, 0, keyType, KEY_READ);
                    if (h == INVALID_HANDLE_VALUE) continue;
                    using var key = RegistryKey.FromHandle(new SafeRegistryHandle(h, true));
                    foreach (var value in new[] { "PortName", "AttachedTo" })
                        if (key.GetValue(value) is string n && ComDb.NameToNum(n.Trim()) > 0) names.Add(n.Trim());
                }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
        return names;
    }

    private static IEnumerable<string> DosDeviceNames()
    {
        var buf = new char[64 * 1024];
        for (int tries = 0; tries < 6; tries++, buf = new char[buf.Length * 2])
        {
            uint n = QueryDosDeviceW(null, buf, (uint)buf.Length);
            if (n != 0) return new string(buf, 0, (int)n).Split('\0', StringSplitOptions.RemoveEmptyEntries);
            if (Marshal.GetLastWin32Error() != ERROR_INSUFFICIENT_BUFFER) break;
        }
        return [];
    }

    private static List<Raw> Enumerate()
    {
        var list = new List<Raw>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var cls in Classes)
        {
            var guid = cls;
            IntPtr set = SetupDiGetClassDevsW(ref guid, null, IntPtr.Zero, 0); // 0: present and not present
            if (set == INVALID_HANDLE_VALUE) continue;
            try
            {
                var data = SP_DEVINFO_DATA.Create();
                for (uint i = 0; SetupDiEnumDeviceInfo(set, i, ref data); i++)
                {
                    string? id = InstanceId(set, ref data);
                    if (id == null || !seen.Add(id)) continue;
                    bool present = CM_Get_DevNode_Status(out uint status, out uint problem, data.DevInst, 0) == CR_SUCCESS;
                    if (!present || (status & DN_HAS_PROBLEM) == 0) problem = 0;
                    string? portName = ReadPortName(set, ref data);
                    string? friendly = Devices.GetStringProperty(set, ref data, SPDRP_FRIENDLYNAME);
                    string? desc = Devices.GetStringProperty(set, ref data, SPDRP_DEVICEDESC);
                    list.Add(new Raw(id, portName, Describe(friendly, desc, portName, id), present, problem,
                        FileTimeProperty(set, ref data, DEVPKEY_Device_LastArrivalDate),
                        FileTimeProperty(set, ref data, DEVPKEY_Device_LastRemovalDate)));
                }
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(set);
            }
        }
        return list;
    }

    /// <summary>Friendly name without the " (COMn)" Windows appends, else the device description.</summary>
    private static string Describe(string? friendly, string? desc, string? portName, string id)
    {
        string? s = friendly;
        if (s != null && portName != null && s.EndsWith($" ({portName})", StringComparison.OrdinalIgnoreCase))
            s = s[..^(portName.Length + 3)];
        s = string.IsNullOrWhiteSpace(s) ? desc : s;
        return string.IsNullOrWhiteSpace(s) ? id : s.Trim();
    }

    private static string? InstanceId(IntPtr set, ref SP_DEVINFO_DATA data)
    {
        var buf = new char[512];
        return SetupDiGetDeviceInstanceIdW(set, ref data, buf, (uint)buf.Length, out uint size) && size > 0
            ? new string(buf, 0, (int)size - 1)
            : null;
    }

    private static string? ReadPortName(IntPtr set, ref SP_DEVINFO_DATA data)
    {
        IntPtr h = SetupDiOpenDevRegKey(set, ref data, DICS_FLAG_GLOBAL, 0, DIREG_DEV, KEY_READ);
        if (h == INVALID_HANDLE_VALUE) return null;
        using var key = RegistryKey.FromHandle(new SafeRegistryHandle(h, true));
        return key.GetValue("PortName") is string s && ComDb.NameToNum(s) > 0 ? s.ToUpperInvariant() : null;
    }

    private static DateTime? FileTimeProperty(IntPtr set, ref SP_DEVINFO_DATA data, DEVPROPKEY key)
    {
        var buf = new byte[8];
        if (!SetupDiGetDevicePropertyW(set, ref data, ref key, out uint type, buf, (uint)buf.Length, out _, 0) ||
            type != DEVPROP_TYPE_FILETIME)
            return null;
        long ft = BitConverter.ToInt64(buf);
        return ft > 0 ? DateTime.FromFileTimeUtc(ft).ToLocalTime() : null;
    }

    // ------------------------------------------------------------------ remove

    /// <summary>
    /// Removes the hidden devices among <paramref name="items"/> one by one (see <see cref="RemoveDevice"/>), then
    /// releases the <see cref="SerialState.NumberOnly"/> numbers one by one. The numbers of removed devices are
    /// released too unless something else uses them. Connected devices are skipped. <paramref name="progress"/>
    /// gets (steps done, total steps, what comes next) before every step and once more at the end.
    /// <paramref name="cancel"/> is checked between steps: what was removed stays removed (and its numbers are
    /// released), the rest is left as it is.
    /// </summary>
    public static SerialCleanResult Remove(Com0comSetup setup, IReadOnlyList<SerialDevice> items, Action<string> log,
        Action<int, int, string>? progress = null, CancellationToken cancel = default)
    {
        var hidden = items.Where(i => i.State == SerialState.Hidden && i.InstanceId != null).ToList();
        var numbers = items.Where(i => i.State == SerialState.NumberOnly && i.PortName != null).ToList();
        int total = hidden.Count + numbers.Count, step = 0;
        var failed = new List<string>();
        var afterReboot = new List<string>();
        var rebootIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var inUseBefore = setup.ComDbInUse() ?? [];
        var tried = new List<SerialDevice>();

        foreach (var h in hidden)
        {
            if (cancel.IsCancellationRequested) break;
            progress?.Invoke(step++, total, $"Removing {h.PortName ?? h.InstanceId} ({h.Description})");
            tried.Add(h);
            if (!RemoveDevice(h.InstanceId!, out bool reboot, out string? error))
            {
                log($"Can't remove {h.InstanceId}: {error}\n");
            }
            else if (reboot)
            {
                log($"{h.InstanceId}: removed when Windows restarts\n");
                rebootIds.Add(h.InstanceId!);
            }
            else
            {
                log($"Removed {h.InstanceId}\n");
            }
        }

        // What is gone now, and which COM numbers no device uses any more.
        progress?.Invoke(step, total, "Checking");
        var raw = Enumerate();
        var stillThere = raw.Select(r => r.InstanceId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        int removed = 0;
        var release = new List<string>();
        foreach (var h in tried)
        {
            if (stillThere.Contains(h.InstanceId!))
            {
                (rebootIds.Contains(h.InstanceId!) ? afterReboot : failed).Add($"{h.PortName ?? h.InstanceId} ({h.Description})");
                continue;
            }
            removed++;
            if (h.PortName != null) release.Add(h.PortName);
        }
        // Removing a device often releases its number already; release the rest unless something else uses it.
        // Numbers of removed devices are always finished, even after a cancel.
        var used = UsedNames(setup, raw);
        void ReleaseUnused(IEnumerable<string> names)
        {
            var inUse = setup.ComDbInUse() ?? [];
            setup.ReleaseComNames(names.Where(n => !used.Contains(n) && inUse.Contains(ComDb.NameToNum(n) - 1)).ToList());
        }
        ReleaseUnused(release);

        int triedNumbers = 0;
        foreach (var n in numbers)
        {
            if (cancel.IsCancellationRequested) break;
            progress?.Invoke(step++, total, $"Releasing {n.PortName}");
            ReleaseUnused([n.PortName!]);
            release.Add(n.PortName!);
            triedNumbers++;
        }

        var inUseAfter = setup.ComDbInUse() ?? [];
        int released = release.Distinct(StringComparer.OrdinalIgnoreCase)
            .Count(n => inUseBefore.Contains(ComDb.NameToNum(n) - 1) && !inUseAfter.Contains(ComDb.NameToNum(n) - 1));
        int skipped = hidden.Count - tried.Count + numbers.Count - triedNumbers;
        progress?.Invoke(step, total, skipped > 0 ? "Cancelled" : "Done");
        if (afterReboot.Count > 0) setup.MarkRebootRequired();
        return new SerialCleanResult(removed, released, failed, afterReboot) { Skipped = skipped };
    }

    /// <summary>
    /// Removes one device by its instance id, following devcon's "remove @id" (Windows-driver-samples
    /// setup/devcon): the device is opened directly with SetupDiOpenDeviceInfo, so devices that are not present
    /// are found too; DIF_REMOVE runs with SP_REMOVEDEVICE_PARAMS scope DI_REMOVEDEVICE_GLOBAL and hardware
    /// profile 0, as devcon sets them; DI_NEEDRESTART / DI_NEEDREBOOT then tell whether Windows finishes
    /// the removal at the next restart. Only SetupAPI calls that every Windows 10 has.
    /// </summary>
    private static bool RemoveDevice(string instanceId, out bool reboot, out string? error)
    {
        reboot = false;
        error = null;
        IntPtr set = SetupDiCreateDeviceInfoList(IntPtr.Zero, IntPtr.Zero);
        if (set == INVALID_HANDLE_VALUE)
        {
            error = new System.ComponentModel.Win32Exception().Message;
            return false;
        }
        try
        {
            var data = SP_DEVINFO_DATA.Create();
            var prm = new SP_REMOVEDEVICE_PARAMS
            {
                ClassInstallHeader = new SP_CLASSINSTALL_HEADER
                {
                    cbSize = (uint)Marshal.SizeOf<SP_CLASSINSTALL_HEADER>(),
                    InstallFunction = DIF_REMOVE,
                },
                Scope = DI_REMOVEDEVICE_GLOBAL,
                HwProfile = 0,
            };
            if (!SetupDiOpenDeviceInfoW(set, instanceId, IntPtr.Zero, 0, ref data) ||
                !SetupDiSetClassInstallParamsW(set, ref data, ref prm, (uint)Marshal.SizeOf<SP_REMOVEDEVICE_PARAMS>()) ||
                !SetupDiCallClassInstaller(DIF_REMOVE, set, ref data))
            {
                error = new System.ComponentModel.Win32Exception().Message;
                return false;
            }
            var ip = new SP_DEVINSTALL_PARAMS { cbSize = (uint)Marshal.SizeOf<SP_DEVINSTALL_PARAMS>(), DriverPath = "" };
            reboot = SetupDiGetDeviceInstallParamsW(set, ref data, ref ip) && (ip.Flags & (DI_NEEDRESTART | DI_NEEDREBOOT)) != 0;
            return true;
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
    }
}
