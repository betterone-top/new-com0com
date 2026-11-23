using System.Globalization;
using Com0com.Core;

namespace Com0com.Cli;

/// <summary>setupcn serial: scan all serial ports (including hidden ones) and remove hidden devices.</summary>
internal static partial class Program
{
    private static bool SerialCmd(Args a, Com0comSetup setup, ConsoleUi ui, bool json)
    {
        string sub = (a.Optional() ?? "scan").ToLowerInvariant();
        switch (sub)
        {
            case "scan" or "list" or "ls":
                a.End();
                return SerialScan(setup, ui, json);

            case "remove" or "rm":
            {
                var what = new List<string>();
                while (a.Next() is { } t) what.Add(t);
                if (what.Count == 0) throw new UsageException("missing port (COM<n>, @<instance id>, hidden or unused)");
                return SerialRemove(setup, ui, what);
            }

            default:
                throw new UsageException($"unknown serial subcommand '{sub}'");
        }
    }

    private static string StateText(SerialState s) => s switch
    {
        SerialState.Connected => "connected",
        SerialState.Hidden => "hidden",
        _ => "unused number",
    };

    private static string When(DateTime? t) => t?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "";

    /// <summary>When a hidden device was last unplugged (or, if unknown, last plugged in).</summary>
    private static DateTime? LastSeen(SerialDevice d) =>
        d.State == SerialState.Hidden ? d.LastRemoval ?? d.LastArrival : null;

    private static bool SerialScan(Com0comSetup setup, ConsoleUi ui, bool json)
    {
        var list = SerialPorts.Scan(setup);
        if (json)
        {
            ui.Print(Json(w =>
            {
                w.WriteStartArray();
                foreach (var d in list)
                {
                    w.WriteStartObject();
                    w.WriteString("port", d.PortName);
                    w.WriteString("state", StateText(d.State));
                    w.WriteString("description", d.Description);
                    w.WriteString("instanceId", d.InstanceId);
                    if (d.ProblemCode != 0) w.WriteNumber("problemCode", d.ProblemCode);
                    if (d.LastArrival is { } arr) w.WriteString("lastArrival", arr.ToString("s", CultureInfo.InvariantCulture));
                    if (d.LastRemoval is { } rem) w.WriteString("lastRemoval", rem.ToString("s", CultureInfo.InvariantCulture));
                    w.WriteEndObject();
                }
                w.WriteEndArray();
            }));
            return true;
        }

        ui.Print($"{"Port",-8} {"State",-14} {"Last seen",-17} Device");
        foreach (var d in list)
        {
            string desc = d.Description + (d.ProblemCode != 0 ? $" (problem code {d.ProblemCode})" : "");
            if (d.InstanceId != null) desc += $"  [{d.InstanceId}]";
            ui.Print($"{d.PortName ?? "-",-8} {StateText(d.State),-14} {When(LastSeen(d)),-17} {desc}");
        }
        int hidden = list.Count(d => d.State == SerialState.Hidden), unused = list.Count(d => d.State == SerialState.NumberOnly);
        ui.Print("");
        ui.Print($"{list.Count(d => d.State == SerialState.Connected)} connected, {hidden} hidden, {unused} unused COM numbers " +
                 "(com0com ports are listed by 'setupcn list').");
        if (hidden > 0) ui.Print("Remove hidden devices:   setupcn serial remove hidden");
        if (unused > 0) ui.Print("Release unused numbers:  setupcn serial remove unused");
        return true;
    }

    private static bool SerialRemove(Com0comSetup setup, ConsoleUi ui, List<string> what)
    {
        var list = SerialPorts.Scan(setup);
        var chosen = new List<SerialDevice>();
        bool ok = true, group = false;
        foreach (var t in what)
        {
            if (t.Equals("hidden", StringComparison.OrdinalIgnoreCase))
            {
                chosen.AddRange(list.Where(d => d.State == SerialState.Hidden));
                group = true;
            }
            else if (t.Equals("unused", StringComparison.OrdinalIgnoreCase))
            {
                chosen.AddRange(list.Where(d => d.State == SerialState.NumberOnly));
                group = true;
            }
            else if (t.StartsWith('@'))
            {
                var d = list.FirstOrDefault(x => x.InstanceId?.Equals(t[1..], StringComparison.OrdinalIgnoreCase) == true);
                if (d == null) { ui.Print($"No serial port device {t[1..]}."); ok = false; }
                else if (!d.Removable) { ui.Print($"{t[1..]} is connected; only hidden devices are removed."); ok = false; }
                else chosen.Add(d);
            }
            else
            {
                var matches = list.Where(x => x.PortName?.Equals(t, StringComparison.OrdinalIgnoreCase) == true).ToList();
                if (matches.Count == 0) { ui.Print($"No serial port {t}."); ok = false; }
                else if (!matches.Any(m => m.Removable)) { ui.Print($"{t} is connected; only hidden devices are removed."); ok = false; }
                else chosen.AddRange(matches.Where(m => m.Removable));
            }
        }
        chosen = chosen.Distinct().ToList();
        if (chosen.Count == 0)
        {
            if (ok) ui.Print("Nothing to remove.");
            return ok;
        }

        if (group)
        {
            // There can be thousands: list the first ones only.
            foreach (var d in chosen.Take(20)) ui.Print($"  {d.PortName ?? "-",-8} {StateText(d.State),-14} {d.Description}");
            if (chosen.Count > 20) ui.Print($"  … and {chosen.Count - 20} more");
            if (!Confirm(ui, $"Remove these {chosen.Count} entries? [y/N] ")) return false;
        }

        var result = StoppableBatch(ui, chosen.Count, token =>
            SerialPorts.Remove(setup, chosen, s => ui.Write(s), PrintProgress(ui), token));
        ui.Print(result.Summary);
        foreach (var f in result.AfterReboot) ui.Print($"Removed when Windows restarts: {f}");
        foreach (var f in result.Failed) ui.Print($"Not removed: {f}");
        return ok && result.Failed.Count == 0; // exit code 3010 when devices go at the next restart
    }
}
