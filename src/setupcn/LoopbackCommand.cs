using System.ComponentModel;
using System.Globalization;
using Com0com.Core;

namespace Com0com.Cli;

/// <summary>"setupcn loopback ...": ports whose data and control lines come back to themselves.</summary>
internal static partial class Program
{
    private static bool LoopbackCmd(Args a, Com0comSetup setup, ConsoleUi ui, bool json)
    {
        string sub = a.Next()?.ToLowerInvariant() ?? "list";
        switch (sub)
        {
            case "list" or "ls":
                a.End();
                return LoopbackList(setup, ui, json);

            case "add":
            {
                string? name = null;
                int num = -1, count = 1;
                bool noService = false;
                var extra = new List<string>();
                while (a.Next() is { } t)
                {
                    switch (t)
                    {
                        case "--id":
                        {
                            string v = a.OptionValue(t);
                            if (!int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out num))
                                throw new UsageException($"invalid pair number '{v}'");
                            break;
                        }
                        case "--no-service":
                            noService = true;
                            break;
                        case "--count" or "-n":
                        {
                            string v = a.OptionValue(t);
                            if (!int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out count) || count < 1 || count > 256)
                                throw new UsageException($"invalid count '{v}' (1-256)");
                            break;
                        }
                        default:
                            if (t.Contains('=')) extra.Add(t);
                            else if (name == null) name = t;
                            else throw new UsageException($"unexpected argument '{t}'");
                            break;
                    }
                }
                string portName = (name ?? C0C.PortNameComClass).ToUpperInvariant();
                string? extraA = extra.Count > 0 ? string.Join(',', extra) : null;
                if (count > 1 && num >= 0) throw new UsageException("--id can't be combined with --count");

                List<int> nums;
                List<string> names = [portName];
                if (count == 1)
                {
                    int n = Loopback.Add(setup, num, portName, extraA);
                    nums = n < 0 ? [] : [n];
                }
                else
                {
                    try { names = Loopback.Names(portName, count); }
                    catch (ArgumentException e) { throw new UsageException(e.Message); }
                    bool cancelled = false;
                    nums = StoppableBatch(ui, count, token =>
                    {
                        var added = Loopback.AddMany(setup, names, extraA, PrintProgress(ui), token);
                        cancelled = token.IsCancellationRequested;
                        return added;
                    });
                    if (cancelled && nums.Count < count)
                        ui.Print($"Cancelled. Added {nums.Count} of {count} loopback ports; the rest were not added.");
                    else if (nums.Count < count)
                        Console.Error.WriteLine($"error: only {nums.Count} of {count} loopback ports were installed");
                }
                if (nums.Count == 0) return false;
                if (!noService)
                {
                    if (!EnsureService(ui)) return false;
                    // A fresh pair needs a moment until PnP has started it and the service opened it.
                    foreach (int n in nums) Loopback.WaitEchoing(n, TimeSpan.FromSeconds(10));
                }

                var infos = Loopback.List(setup).Where(l => nums.Contains(l.Num)).ToList();
                if (json)
                {
                    ui.Print(Json(w => WriteLoopbacks(w, infos)));
                }
                else
                {
                    foreach (var info in infos)
                        ui.Print($"Installed loopback {info.PortName ?? C0C.PortId(true, info.Num)} (pair {info.Num}, echo port {info.EchoPort}).");
                    if (noService) ui.Print("Data is echoed while 'setupcn loopback run' or the loopback service runs.");
                }

                // nums are in the order of names (adding stops at the first failure).
                bool numbered = true;
                for (int i = 0; i < nums.Count; i++)
                {
                    if (Com0comSetup.PortsClassName(names[i]).RealName is not { } wanted) continue;
                    var info = infos.FirstOrDefault(l => l.Num == nums[i]);
                    if (info?.PortName?.Equals(wanted, StringComparison.OrdinalIgnoreCase) == true) continue;
                    numbered = false;
                    Console.Error.WriteLine($"warning: pair {nums[i]} got {info?.PortName ?? "no COM number"} instead of {wanted}; " +
                                            $"rename it with: setupcn set {C0C.PortId(true, nums[i])} RealPortName={wanted}");
                }
                return nums.Count == count && numbered;
            }

            case "remove" or "rm":
            {
                var items = new List<string>();
                while (a.Next() is { } t) items.Add(t);
                if (items.Count == 0) throw new UsageException("missing loopback (pair number or port name)");
                var nums = new List<int>();
                bool ok = true;
                IReadOnlyList<PairInfo>? pairs = null;
                IReadOnlyList<PairInfo> Pairs() => pairs ??= setup.ListPairs();
                if (items.Any(t => t.Equals("all", StringComparison.OrdinalIgnoreCase)))
                {
                    if (items.Count > 1) throw new UsageException("'all' can't be combined with other loopback ports");
                    nums.AddRange(Loopback.Registered().Order());
                    if (nums.Count == 0) { ui.Print("No loopback ports are installed."); return true; }
                    if (!Confirm(ui, $"This removes all {nums.Count} loopback ports. Continue? [y/N] ")) return false;
                }
                foreach (var item in items.Where(t => !t.Equals("all", StringComparison.OrdinalIgnoreCase)))
                {
                    int n = Loopback.Resolve(Pairs, item);
                    if (n < 0)
                    {
                        ui.Print($"'{item}' is not a loopback port.");
                        ok = false;
                        continue;
                    }
                    nums.Add(n);
                }
                return nums.Count > 0 ? RemovePairs(setup, ui, nums, pairs) && ok : ok;
            }

            case "run":
            {
                a.End();
                using var cts = new CancellationTokenSource();
                Console.CancelKeyPress += (_, e) =>
                {
                    e.Cancel = true;
                    cts.Cancel();
                };
                if (LoopbackService.Query() == ServiceState.Running)
                    ui.Print("Note: the loopback service is running and already holds the echo ports.");
                ui.Print("Echoing the loopback ports; press Ctrl+C to stop.");
                new LoopbackEcho(text => ui.Print($"{DateTime.Now:HH:mm:ss} {text}")).Run(cts.Token);
                return true;
            }

            case "service":
            {
                string what = a.Required("service subcommand (install, uninstall, start, stop, status)").ToLowerInvariant();
                a.End();
                switch (what)
                {
                    case "install":
                        LoopbackService.Install(ExePath());
                        ui.Print($"Installed the service {LoopbackService.Name} ({LoopbackService.CommandLine(ExePath())}).");
                        LoopbackService.Start();
                        ui.Print("Started the loopback service.");
                        return true;
                    case "uninstall":
                        LoopbackService.Uninstall();
                        ui.Print("Removed the loopback service.");
                        return true;
                    case "start":
                        LoopbackService.Start();
                        ui.Print("Started the loopback service.");
                        return true;
                    case "stop":
                        LoopbackService.Stop();
                        ui.Print("Stopped the loopback service.");
                        return true;
                    case "status":
                    {
                        var st = LoopbackService.Query();
                        if (json)
                            ui.Print(Json(w =>
                            {
                                w.WriteStartObject();
                                w.WriteString("name", LoopbackService.Name);
                                w.WriteString("state", Lower(st));
                                w.WriteEndObject();
                            }, indented: false));
                        else
                            ui.Print($"{LoopbackService.Name}: {Describe(st)}");
                        return true;
                    }
                    default:
                        throw new UsageException($"unknown service subcommand '{what}'");
                }
            }

            case LoopbackService.RunArgument:
                throw new UsageException($"'loopback {LoopbackService.RunArgument}' is started by the Windows service manager; use 'setupcn loopback run' to echo in the foreground");

            default:
                throw new UsageException($"unknown loopback subcommand '{sub}'");
        }
    }

    /// <summary>Installs and starts the loopback service when needed.</summary>
    private static bool EnsureService(ConsoleUi ui)
    {
        try
        {
            var st = LoopbackService.Query();
            if (st == ServiceState.Running) return true;
            if (st == ServiceState.NotInstalled)
            {
                LoopbackService.Install(ExePath());
                ui.Print($"Installed the loopback service ({LoopbackService.Name}).");
            }
            LoopbackService.Start();
            ui.Print("Started the loopback service.");
            return true;
        }
        catch (Win32Exception e)
        {
            Console.Error.WriteLine($"error: loopback service: {e.Message}");
            return false;
        }
    }

    private static string ExePath() => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "setupcn.exe");

    private static string Lower<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();

    private static string Describe(ServiceState st) => st switch
    {
        ServiceState.NotInstalled => "not installed",
        ServiceState.StartPending => "starting",
        ServiceState.StopPending => "stopping",
        _ => Lower(st),
    };

    private static string Describe(EchoState st) => st switch
    {
        EchoState.Echoing => "echoing",
        EchoState.Idle => "not echoed (loopback service not running)",
        EchoState.InUse => "echo port used by another program",
        _ => "pair not installed",
    };

    private static void WriteLoopbacks(System.Text.Json.Utf8JsonWriter w, IEnumerable<LoopbackInfo> items)
    {
        w.WriteStartArray();
        foreach (var l in items)
        {
            w.WriteStartObject();
            w.WriteNumber("num", l.Num);
            w.WriteString("port", l.PortName);
            w.WriteString("echoPort", l.EchoPort);
            w.WriteString("state", Lower(l.State));
            w.WriteBoolean("wired", l.Wired);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    private static bool LoopbackList(Com0comSetup setup, ConsoleUi ui, bool json)
    {
        var list = Loopback.List(setup);
        if (json)
        {
            ui.Print(Json(w => WriteLoopbacks(w, list)));
            return true;
        }
        ui.Print($"Loopback service: {Describe(LoopbackService.Query())}");
        if (list.Count == 0)
        {
            ui.Print("No loopback ports. Add one with: setupcn loopback add [COM<n>]");
            return true;
        }
        ui.Print($"{"Pair",-5} {"Port",-10} {"Echo port",-10} State");
        foreach (var l in list)
        {
            string state = Describe(l.State);
            if (l.PortName != null && !l.Wired) state += "; control lines not looped (parameters changed)";
            ui.Print($"{l.Num,-5} {l.PortName ?? "-",-10} {l.EchoPort,-10} {state}");
        }
        return true;
    }
}
