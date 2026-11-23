using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using static Com0com.Core.Native.LoopbackNative;

namespace Com0com.Core;

/// <summary>State of the echo end of a loopback port.</summary>
public enum EchoState
{
    /// <summary>The pair (or its echo port) doesn't exist.</summary>
    Missing,
    /// <summary>The echo port is closed: nothing echoes the data.</summary>
    Idle,
    /// <summary>The echo port is open and the loopback service is running.</summary>
    Echoing,
    /// <summary>The echo port is open but the loopback service isn't running (another program uses it).</summary>
    InUse,
}

/// <summary>A registered loopback port.</summary>
/// <param name="Num">Pair number.</param>
/// <param name="PortName">Name applications open (side A), null when the pair isn't installed.</param>
/// <param name="EchoPort">Hidden side B the loopback service keeps open.</param>
public sealed record LoopbackInfo(int Num, string? PortName, string EchoPort, EchoState State, bool Wired);

/// <summary>Outcome of a batch: entries done, and entries not touched because it was cancelled.</summary>
public readonly record struct BatchResult(int Done, int Skipped)
{
    public bool Cancelled => Skipped > 0;
}

/// <summary>
/// A loopback port is a pair whose side A is wired back to itself:
/// <list type="bullet">
/// <item>control lines by the driver: cts=lrts, dsr=ldtr, dcd=ldtr (a loopback plug);</item>
/// <item>data by the loopback service, which keeps the hidden side B open and writes back everything it reads.</item>
/// </list>
/// The pair numbers are kept in HKLM\SOFTWARE\NewVirtualSerial\Loopback (see <see cref="Product"/> for the
/// move from the earlier name).
/// </summary>
public static class Loopback
{
    private const string SubKey = "Loopback";

    public const string RegistryPath = Product.RegistryPath + @"\" + SubKey;

    /// <summary>Side A: control lines looped back locally (RTS → CTS, DTR → DSR and DCD).</summary>
    public const string WiringA = "cts=lrts,dsr=ldtr,dcd=ldtr";

    /// <summary>Side B: hidden from port enumerators; only the loopback service opens it.</summary>
    public const string ParametersB = "HiddenMode=yes";

    // ------------------------------------------------------------------ registration

    public static List<int> Registered()
    {
        var list = new List<int>();
        using var key = Product.OpenForReading(SubKey);
        if (key == null) return list;
        foreach (var name in key.GetValueNames())
            if (int.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out int n)) list.Add(n);
        list.Sort();
        return list;
    }

    public static bool IsRegistered(int num) => Registered().Contains(num);

    /// <summary>
    /// Keys a change is written to: the current one, and the old one while it still exists, because a loopback
    /// service of the earlier version (NewVirtualCOMPairLoopback) may still be running and reading it. The old
    /// key is deleted when the service is installed under the new name.
    /// </summary>
    private static List<string> WritePaths()
    {
        Product.MigrateRegistry(); // never start a new list next to an old one that wasn't copied yet
        var paths = new List<string> { RegistryPath };
        using var legacy = Registry.LocalMachine.OpenSubKey(Product.LegacyRegistryPath);
        if (legacy != null) paths.Add(Product.LegacyRegistryPath + @"\" + SubKey);
        return paths;
    }

    public static void Register(int num)
    {
        foreach (var path in WritePaths())
        {
            using var key = Registry.LocalMachine.CreateSubKey(path, true);
            key.SetValue(num.ToString(CultureInfo.InvariantCulture), 1, RegistryValueKind.DWord);
        }
    }

    public static void Unregister(int num)
    {
        foreach (var path in WritePaths())
        {
            using var key = Registry.LocalMachine.OpenSubKey(path, true);
            key?.DeleteValue(num.ToString(CultureInfo.InvariantCulture), false);
        }
    }

    public static void UnregisterAll()
    {
        Registry.LocalMachine.DeleteSubKeyTree(RegistryPath, false);
        Registry.LocalMachine.DeleteSubKeyTree(Product.LegacyRegistryPath + @"\" + SubKey, false);
    }

    // ------------------------------------------------------------------ ports

    /// <summary>Name of the echo end (side B) of pair <paramref name="num"/>.</summary>
    public static string EchoPortName(int num)
    {
        var p = new PortParameters(C0C.PortId(false, num));
        try { p.Load(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        string name = p.PortName;
        if (C0C.IsComClass(name)) name = p.RealPortName.Length > 0 ? p.RealPortName : C0C.PortId(false, num);
        return name;
    }

    internal static string DevicePath(string portName) => @"\\.\" + portName;

    /// <summary>True when the control lines of side A are looped back.</summary>
    public static bool IsWired(PortParameters a) =>
        a.GetValue("cts") == "lrts" && a.GetValue("dsr") == "ldtr" && a.GetValue("dcd") == "ldtr";

    /// <summary>Opens and closes the port to see whether somebody holds it.</summary>
    public static EchoState Probe(string portName)
    {
        var h = CreateFileW(DevicePath(portName), GENERIC_READ | GENERIC_WRITE, 0, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (h == INVALID_HANDLE_VALUE)
        {
            int err = Marshal.GetLastWin32Error();
            return err is ERROR_ACCESS_DENIED or ERROR_SHARING_VIOLATION ? EchoState.InUse : EchoState.Missing;
        }
        CloseHandle(h);
        return EchoState.Idle;
    }

    public static List<LoopbackInfo> List(Com0comSetup setup)
    {
        var pairs = setup.ListPairs();
        bool serviceRunning = LoopbackService.Query() == ServiceState.Running;
        var list = new List<LoopbackInfo>();
        foreach (int n in Registered())
        {
            var pair = pairs.FirstOrDefault(p => p.Num == n);
            string echo = pair != null ? pair.B.DisplayName : EchoPortName(n);
            if (pair == null)
            {
                list.Add(new LoopbackInfo(n, null, echo, EchoState.Missing, false));
                continue;
            }
            var state = Probe(echo);
            if (state == EchoState.InUse && serviceRunning) state = EchoState.Echoing;
            list.Add(new LoopbackInfo(n, pair.A.DisplayName, echo, state, IsWired(pair.A.Parameters)));
        }
        return list;
    }

    /// <summary>
    /// Resolves a pair number, port identifier (CNCA3) or port name (COM5) to a registered loopback.
    /// Returns -1 when nothing matches.
    /// </summary>
    public static int Resolve(Com0comSetup setup, string what) => Resolve(() => setup.ListPairs(), what);

    /// <summary>As <see cref="Resolve(Com0comSetup, string)"/>; <paramref name="pairs"/> is only called for port names.</summary>
    public static int Resolve(Func<IReadOnlyList<PairInfo>> pairs, string what)
    {
        var registered = Registered();
        if (int.TryParse(what, NumberStyles.None, CultureInfo.InvariantCulture, out int n))
            return registered.Contains(n) ? n : -1;
        if (C0C.TryParsePortId(what, out _, out n))
            return registered.Contains(n) ? n : -1;
        foreach (var p in pairs())
            if (registered.Contains(p.Num) &&
                (p.A.DisplayName.Equals(what, StringComparison.OrdinalIgnoreCase) ||
                 p.A.Parameters.PortName.Equals(what, StringComparison.OrdinalIgnoreCase)))
                return p.Num;
        return -1;
    }

    // ------------------------------------------------------------------ add / remove

    /// <summary>
    /// Installs a pair wired as a loopback port named <paramref name="portName"/> (COM# lets Windows pick the
    /// number) and registers it for the loopback service. <paramref name="extraA"/> are additional parameters
    /// for side A (e.g. EmuBR=yes). Returns the pair number or -1.
    /// </summary>
    public static int Add(Com0comSetup setup, int num, string portName, string? extraA = null)
    {
        // COM<n> is installed as COM# and renamed, so the port is listed under "Ports (COM & LPT)".
        var (name, real) = Com0comSetup.PortsClassName(portName);
        if (!setup.IsComNameFree(real)) return -1;
        if (C0C.IsComClass(name) && !setup.EnsureComClassInf()) return -1;
        var reserved = setup.ReserveComNames([real]);
        try
        {
            int n = setup.InstallPair(num, ParametersForA(name, extraA), ParametersForB());
            if (n < 0) return -1;
            Register(n);
            if (!setup.AssignComNames(n, real, null, reserved))
            {
                setup.WaitForInstallCompletion(30, false);
                setup.AssignComNames(n, real, null, reserved);
            }
            setup.WaitPairReady(n);
            return n;
        }
        finally
        {
            setup.ReleaseComNames(reserved);
        }
    }

    /// <summary>
    /// Names for <paramref name="count"/> ports starting with <paramref name="first"/>: COM9 → COM9, COM10, ...;
    /// COM# → COM# each time. Throws <see cref="ArgumentException"/> for other names when count &gt; 1.
    /// </summary>
    public static List<string> Names(string first, int count)
    {
        if (count < 1) throw new ArgumentException("the count must be at least 1");
        if (count == 1) return [first];
        if (C0C.IsComClass(first)) return Enumerable.Repeat(C0C.PortNameComClass, count).ToList();
        if (!Com0comSetup.IsComNumberName(first))
            throw new ArgumentException($"several ports need a name COM<n> or COM# (got '{first}')");
        int start = Com0comSetup.ComNumber(first);
        if (start + count - 1 > 4096) throw new ArgumentException($"COM{start} + {count} ports goes beyond COM4096");
        return Enumerable.Range(start, count).Select(i => "COM" + i.ToString(CultureInfo.InvariantCulture)).ToList();
    }

    /// <summary>
    /// Installs several loopback ports in one go: all pairs first, then one wait for Windows to install the
    /// Ports class drivers, then the COM numbers. Much faster than one <see cref="Add"/> after the other.
    /// <paramref name="status"/> gets progress messages. Returns the installed pair numbers (fewer if one failed;
    /// the ones before it stay installed).
    /// </summary>
    /// <param name="progress">(steps done, total steps, what comes next): adding, then numbering the COM ports.</param>
    /// <param name="cancel">
    /// Stops adding pairs. The pairs added by then are finished (numbered, registered), so none is left half done.
    /// </param>
    public static List<int> AddMany(Com0comSetup setup, IReadOnlyList<string> portNames, string? extraA = null,
        Action<int, int, string>? progress = null, CancellationToken cancel = default)
    {
        var parts = portNames.Select(Com0comSetup.PortsClassName).ToList();
        var wanted = parts.Where(p => p.RealName != null).Select(p => p.RealName!).ToList();
        if (wanted.Distinct(StringComparer.OrdinalIgnoreCase).Count() != wanted.Count)
            throw new ArgumentException("the same port name is given twice");
        foreach (var real in wanted)
            if (!setup.IsComNameFree(real)) return [];
        if (parts.Any(p => C0C.IsComClass(p.PortName)) && !setup.EnsureComClassInf()) return [];

        var reserved = setup.ReserveComNames(wanted);
        var done = new List<(int Num, string? Real)>();
        try
        {
            int total = parts.Count + wanted.Count; // adding + numbering
            foreach (var (name, real) in parts)
            {
                if (cancel.IsCancellationRequested) break;
                progress?.Invoke(done.Count, total, $"Adding {real ?? name}");
                int n = setup.InstallPair(-1, ParametersForA(name, extraA), ParametersForB());
                if (n < 0) break;
                Register(n);
                done.Add((n, real));
            }

            // Only what was added still needs numbering (fewer steps after a cancel).
            var toNumber = done.Where(d => d.Real != null).ToList();
            total = done.Count + toNumber.Count;
            int step = done.Count;

            // Windows installs the Ports class driver of every new port in the background, one after the other.
            if (toNumber.Count > 0)
            {
                progress?.Invoke(step, total, "Waiting for Windows to set up the ports");
                setup.WaitForInstallCompletion(30 + 15 * done.Count, false);
            }
            var failed = new List<(int Num, string Wanted)>();
            foreach (var (n, real) in toNumber)
            {
                progress?.Invoke(step++, total, $"Numbering {real}");
                if (!setup.AssignComNames(n, real!, null, reserved)) failed.Add((n, real!));
            }
            // Second try once Windows has finished with all the others (its numbers stay reserved meanwhile).
            for (int i = 0; i < failed.Count; i++)
            {
                progress?.Invoke(step, total, $"Numbering {failed[i].Wanted} again");
                setup.WaitForInstallCompletion(30, false);
                if (setup.AssignComNames(failed[i].Num, failed[i].Wanted, null, reserved)) failed.RemoveAt(i--);
            }
            foreach (var (n, _) in done) setup.WaitPairReady(n, 10);
            progress?.Invoke(total, total, done.Count < parts.Count && cancel.IsCancellationRequested ? "Cancelled" : "Done");
        }
        finally
        {
            setup.ReleaseComNames(reserved);
        }
        return done.Select(d => d.Num).ToList();
    }

    /// <summary>
    /// All parameters at their defaults except the port name. com0com keeps the parameters of removed pairs
    /// in the registry; a reused pair number must not inherit e.g. PlugInMode or ExclusiveMode.
    /// </summary>
    private static string Defaults() =>
        string.Join(',', new PortParameters(C0C.PortId(true, 0)).Format(true).Split(',')
            .Where(p => !p.StartsWith("PortName=", StringComparison.OrdinalIgnoreCase)));

    /// <summary>Parameters for side A: defaults, the name, the loopback wiring, then the user's extras.</summary>
    public static string ParametersForA(string portName, string? extra = null)
    {
        string s = $"{Defaults()},PortName={portName},{WiringA}";
        return string.IsNullOrWhiteSpace(extra) ? s : s + "," + extra;
    }

    /// <summary>Parameters for side B: defaults, default name, hidden.</summary>
    public static string ParametersForB() => $"{Defaults()},PortName=-,{ParametersB}";

    /// <summary>
    /// Unregisters the loopback, lets the service close the echo port, removes the pair and resets its
    /// parameters (com0com keeps them, and a later pair with the same number must not become a loopback).
    /// A loopback whose pair is already gone (removed with setupc / setupg) is just forgotten.
    /// </summary>
    public static bool Remove(Com0comSetup setup, int num) => RemoveMany(setup, [num]).Done == 1;

    /// <summary>
    /// Removes several pairs (loopbacks and plain pairs). All loopbacks are unregistered first, so the service
    /// releases every echo port within one registry sync instead of one sync per pair. Returns the number of
    /// pairs removed; <paramref name="status"/> gets progress messages.
    /// </summary>
    public static BatchResult RemoveMany(Com0comSetup setup, IReadOnlyList<int> nums,
        Action<int, int, string>? progress = null, IReadOnlyList<PairInfo>? pairs = null, CancellationToken cancel = default)
    {
        var list = nums.Distinct().ToList();
        var all = (pairs ?? setup.ListPairs()).ToDictionary(p => p.Num);
        var installed = all.Keys.ToHashSet();
        var loops = list.Where(IsRegistered).ToHashSet();
        if (loops.Count > 0) progress?.Invoke(0, list.Count, "Releasing the loopback ports");
        foreach (int n in loops) Unregister(n);
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(5 + loops.Count / 4);
        foreach (int n in loops.Where(installed.Contains))
            WaitReleased(EchoPortName(n), TimeSpan.FromTicks(Math.Max(0, (until - DateTime.UtcNow).Ticks)));

        int removed = 0, i = 0;
        foreach (int n in list)
        {
            if (cancel.IsCancellationRequested)
            {
                // Released above for speed, but not removed now: make them working loopbacks again.
                foreach (int rest in list.Skip(i).Where(loops.Contains)) Register(rest);
                break;
            }
            progress?.Invoke(i++, list.Count, $"Removing pair {n}");
            if (loops.Contains(n) && !installed.Contains(n))
            {
                ResetParameters(n);
                removed++;
                continue;
            }
            if (!setup.RemovePair(n))
            {
                // Still installed (e.g. the port is in use and the user cancelled): keep it a working loopback.
                if (loops.Contains(n)) Register(n);
                continue;
            }
            if (loops.Contains(n)) ResetParameters(n);
            // A port held open is removed only at the next reboot, and Windows then keeps its COM number
            // marked as in use for good. The number belonged to this pair, so give it back now.
            var names = (all.TryGetValue(n, out var pair) ? new[] { pair.A, pair.B } : [])
                .Where(port => C0C.IsComClass(port.Parameters.PortName) && Com0comSetup.IsComNumberName(port.Parameters.RealPortName))
                .Select(port => port.Parameters.RealPortName).ToList();
            setup.ReleaseComNames(names);
            removed++;
        }
        int skipped = list.Count - i;
        progress?.Invoke(i, list.Count, skipped > 0 ? "Cancelled" : "Done");
        return new BatchResult(removed, skipped);
    }

    private static void ResetParameters(int num)
    {
        foreach (bool isA in new[] { true, false })
        {
            try
            {
                var p = new PortParameters(C0C.PortId(isA, num));
                p.Load();
                if (p.TryApply("-", out _)) p.Save();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
            }
        }
    }

    /// <summary>Waits until the service has opened the echo port of pair <paramref name="num"/>.</summary>
    public static bool WaitEchoing(int num, TimeSpan timeout)
    {
        string echo = EchoPortName(num);
        var until = DateTime.UtcNow + timeout;
        while (Probe(echo) != EchoState.InUse)
        {
            if (DateTime.UtcNow >= until) return false;
            Thread.Sleep(250);
        }
        return true;
    }

    /// <summary>Waits until nobody holds the port (the service checks the registry every second).</summary>
    public static bool WaitReleased(string portName, TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (Probe(portName) == EchoState.InUse)
        {
            if (DateTime.UtcNow >= until) return false;
            Thread.Sleep(200);
        }
        return true;
    }
}
