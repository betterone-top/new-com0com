using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Ellipse = Avalonia.Controls.Shapes.Ellipse;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Com0com.Core;

namespace Com0com.Setupgn;

/// <summary>
/// The new GUI: a list of the installed port pairs and loopback ports with Add / Edit / Remove, and the
/// state of the loopback service at the bottom. Everything else (pin wiring, all parameters) stays in the
/// classic window (setupg) and setupcn.
/// </summary>
internal sealed class MainWindow : Window
{
    private static readonly Color Green = Color.FromRgb(0x10, 0x7C, 0x10);
    private static readonly Color Orange = Color.FromRgb(0xB3, 0x6B, 0x00);
    private static readonly Color Red = Color.FromRgb(0xC4, 0x2B, 0x1C);
    private static readonly Color Grey = Color.FromRgb(0x6E, 0x6E, 0x6E);

    private readonly Com0comSetup _setup;
    private readonly ListBox _list = new() { Background = Brushes.Transparent, SelectionMode = SelectionMode.Multiple };
    private readonly TextBlock _empty = new()
    {
        Text = "No port pairs yet.\nAdd a pair of connected ports, or a loopback port that answers itself.",
        TextAlignment = TextAlignment.Center,
        Foreground = Ui.Muted,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        IsVisible = false,
    };
    private readonly Button _addPair = Ui.Button("Add pair", accent: true);
    private readonly Button _addLoopback = Ui.Button("Add loopback");
    private readonly Button _edit = Ui.Button("Edit");
    private readonly Button _remove = Ui.Button("Remove");
    private readonly Button _scan = Ui.Button("Scan ports");
    private readonly Button _refresh = new() { Content = "⟳", MinWidth = 36, HorizontalContentAlignment = HorizontalAlignment.Center };
    private readonly Button _more = new() { Content = "⋯", MinWidth = 36, HorizontalContentAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _serviceText = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Ellipse _serviceDot = new() { Width = 9, Height = 9, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 8, 0) };
    private readonly Button _serviceButton = new() { MinWidth = 88, HorizontalContentAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _status = new() { Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _count = new() { Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 12, 0) };

    // Batch progress (several pairs removed / loopbacks added): bar and Cancel under the service bar.
    private readonly ProgressBar _progress = new() { Minimum = 0, Height = 6, MinWidth = 0, Margin = new Thickness(0, 4, 0, 0) };
    private readonly TextBlock _batchText = new() { Foreground = Ui.Muted, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Button _cancel = Ui.Button("Cancel");
    private readonly DockPanel _progressRow = new() { IsVisible = false, Margin = new Thickness(0, 8, 0, 0) };

    /// <summary>Set during a batch; Cancel / Esc / closing the window stop it after the current entry.</summary>
    private CancellationTokenSource? _cts;

    /// <summary>A list row. <see cref="Pair"/> is null for a loopback whose pair was removed by another tool.</summary>
    private sealed record Item(int Num, PairInfo? Pair, LoopbackInfo? Loop, Border Chip, TextBlock ChipText);

    private List<Item> _items = [];

    /// <summary>
    /// When each pair was first seen with a port Windows is still setting up. Such pairs are reloaded every poll
    /// and shown as "Setting up", but only for <see cref="SettleTimeout"/>: a port that never gets ready (e.g. no
    /// COM number) must not keep rebuilding the list.
    /// </summary>
    private readonly Dictionary<int, DateTime> _settlingSince = [];
    private static readonly TimeSpan SettleTimeout = TimeSpan.FromSeconds(60);
    private ServiceState _service = ServiceState.Other;
    private bool _busy, _rebootAsked;

    /// <summary>
    /// Last background state query. Probing opens the echo ports for a moment; operations wait for it, so a
    /// probe never holds a port that is about to be restarted or removed.
    /// </summary>
    private Task _probe = Task.CompletedTask;
    private readonly StringBuilder _logText = new();
    private LogWindow? _logWindow;

    public MainWindow()
    {
        Title = "NewVirtualSerial";
        Icon = App.Icon;
        Width = 680;
        Height = 460;
        MinWidth = 560;
        MinHeight = 340;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        _setup = new Com0comSetup(new GuiUi(this), new SetupOptions { InfDirectory = DefaultInfDir(), FastInstall = true, SkipStaleNumbers = true });

        // ---- toolbar
        ToolTip.SetTip(_addPair, "Two ports connected to each other (virtual null-modem cable).");
        ToolTip.SetTip(_addLoopback, "One port that gets back what it sends (loopback plug).");
        ToolTip.SetTip(_scan, "All serial ports, including hidden ones (installed before, not plugged in now), and clean them up.");
        ToolTip.SetTip(_refresh, "Refresh (F5)");
        ToolTip.SetTip(_more, "More");
        _addPair.Click += async (_, _) => await AddPairAsync();
        _addLoopback.Click += async (_, _) => await AddLoopbackAsync();
        _edit.Click += async (_, _) => await EditAsync();
        _remove.Click += async (_, _) => await RemoveAsync();
        _refresh.Click += async (_, _) => await RefreshAsync();
        _scan.Click += async (_, _) => await ScanPortsAsync();
        _more.Flyout = BuildMenu();

        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _addPair, _addLoopback, _edit, _remove } };
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _scan, _refresh, _more } };
        var toolbar = new DockPanel { Margin = new Thickness(16, 14, 16, 10) };
        DockPanel.SetDock(right, Dock.Right);
        toolbar.Children.Add(right);
        toolbar.Children.Add(left);

        // ---- list
        _list.SelectionChanged += (_, _) => UpdateButtons();
        _list.DoubleTapped += async (_, _) => await EditAsync();
        var listBorder = new Border
        {
            BorderBrush = Ui.Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Background = Brushes.White,
            Margin = new Thickness(16, 0, 16, 12),
            ClipToBounds = true,
            Child = new Panel { Children = { _list, _empty } },
        };

        // ---- loopback service bar
        _serviceButton.Click += async (_, _) => await ServiceButtonAsync();
        var serviceRow = new DockPanel();
        DockPanel.SetDock(_serviceButton, Dock.Right);
        DockPanel.SetDock(_count, Dock.Right);
        serviceRow.Children.Add(_serviceButton);
        serviceRow.Children.Add(_count);
        // Left part: dot, service text, then the status of the current operation (cut off with "…" before the count).
        var serviceLeft = new DockPanel();
        DockPanel.SetDock(_serviceDot, Dock.Left);
        DockPanel.SetDock(_serviceText, Dock.Left);
        serviceLeft.Children.Add(_serviceDot);
        serviceLeft.Children.Add(_serviceText);
        serviceLeft.Children.Add(_status);
        serviceRow.Children.Add(serviceLeft);
        _cancel.Margin = new Thickness(12, 0, 0, 0);
        ToolTip.SetTip(_cancel, "Stop after the current entry. What is done by then stays done.");
        _cancel.Click += (_, _) => RequestCancel();
        DockPanel.SetDock(_cancel, Dock.Right);
        _progressRow.Children.Add(_cancel);
        _cancel.VerticalAlignment = VerticalAlignment.Center;
        _progressRow.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _batchText, _progress } });
        var footer = new Border
        {
            Background = Ui.Footer,
            Padding = new Thickness(16, 10),
            Child = new StackPanel { Children = { serviceRow, _progressRow } },
        };

        var root = new DockPanel();
        DockPanel.SetDock(toolbar, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(toolbar);
        root.Children.Add(footer);
        root.Children.Add(listBorder);
        Content = root;

        KeyDown += async (_, e) =>
        {
            if (e.Key == Key.F5) await RefreshAsync();
            else if (e.Key == Key.Escape && _cts != null) RequestCancel();
            else if (e.Key == Key.Delete && _list.IsKeyboardFocusWithin) await RemoveAsync();
            else if (e.Key == Key.A && e.KeyModifiers == KeyModifiers.Control && _list.IsKeyboardFocusWithin && !_busy)
            {
                _list.SelectAll();
                e.Handled = true;
            }
        };
        // Closing in the middle of an operation would kill it half-way (e.g. a half-installed pair).
        Closing += (_, e) =>
        {
            if (!_busy) return;
            e.Cancel = true;
            RequestCancel(); // a batch stops after the current entry; then the window can be closed
        };
        Opened += async (_, _) => await RefreshAsync();

        // Keep the service and echo state current (the service may take a moment to open a new port).
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += async (_, _) => await PollAsync();
        timer.Start();
        UpdateButtons();
    }

    private static string DefaultInfDir()
    {
        foreach (var dir in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
            if (File.Exists(Path.Combine(dir, C0C.InfName))) return dir;
        return AppContext.BaseDirectory;
    }

    /// <summary>The selected rows (Ctrl+click, Shift+click, Ctrl+A select several).</summary>
    private List<Item> SelectedItems =>
        _list.Selection.SelectedIndexes.Where(i => i >= 0 && i < _items.Count).Order().Select(i => _items[i]).ToList();

    /// <summary>The selected row when exactly one is selected.</summary>
    private Item? Selected => SelectedItems is [var one] ? one : null;

    private void UpdateButtons()
    {
        int count = SelectedItems.Count;
        _addPair.IsEnabled = _addLoopback.IsEnabled = _refresh.IsEnabled = _more.IsEnabled = _scan.IsEnabled = !_busy;
        _edit.IsEnabled = count == 1 && !_busy;
        _remove.IsEnabled = count > 0 && !_busy;
        _remove.Content = count > 1 ? $"Remove ({count})" : "Remove";
        _serviceButton.IsEnabled = !_busy;
        _list.IsEnabled = !_busy;

        // "12 pairs · 80 loopback ports · 3 selected"
        var parts = new List<string>();
        int pairs = _items.Count(i => i.Loop == null), loops = _items.Count - pairs;
        if (pairs > 0 || loops == 0) parts.Add(Ui.Count(pairs, "pair", "pairs"));
        if (loops > 0) parts.Add(Ui.Count(loops, "loopback port", "loopback ports"));
        if (count > 1) parts.Add($"{count} selected");
        _count.Text = string.Join(" · ", parts);
    }

    // ------------------------------------------------------------------ list

    private async Task RefreshAsync()
    {
        if (_busy) return;
        var keep = SelectedItems.Select(i => i.Num).ToHashSet();
        try
        {
            await WaitProbe();
            var task = Task.Run(() =>
            {
                var p = _setup.ListPairs();
                var l = Loopback.List(_setup);
                return (p, l, LoopbackService.Query());
            });
            _probe = task;
            var (pairs, loops, service) = await task;
            Show(pairs, loops, service, keep);
        }
        catch (Exception e)
        {
            AppendLog($"ERROR: {e.Message}\n");
            await MessageDialog.ShowAsync(this, e.Message, Buttons.Ok, DialogKind.Error);
        }
    }

    private void Show(List<PairInfo> pairs, List<LoopbackInfo> loops, ServiceState service, IReadOnlySet<int> keep)
    {
        foreach (int gone in _settlingSince.Keys.Where(n => pairs.All(p => p.Num != n)).ToList()) _settlingSince.Remove(gone);
        _items = [];
        var views = new List<Control>();
        foreach (var p in pairs)
        {
            var loop = loops.FirstOrDefault(l => l.Num == p.Num);
            var (chip, chipText) = MakeChip();
            var item = new Item(p.Num, p, loop, chip, chipText);
            UpdateChip(item);
            _items.Add(item);
            views.Add(MakeRow(item, views.Count + 1));
        }
        // Loopbacks whose pair is gone (removed with setupc / setupg): shown so they can be cleaned up.
        foreach (var l in loops.Where(l => pairs.All(p => p.Num != l.Num)))
        {
            var (chip, chipText) = MakeChip();
            var item = new Item(l.Num, null, l, chip, chipText);
            UpdateChip(item);
            _items.Add(item);
            views.Add(MakeRow(item, views.Count + 1));
        }
        _list.ItemsSource = views;
        _empty.IsVisible = _items.Count == 0;
        Select(keep);
        ShowService(service, loops.Count);
        UpdateButtons();
    }

    private static (Border, TextBlock) MakeChip()
    {
        var text = new TextBlock { FontSize = 12, FontWeight = FontWeight.SemiBold };
        var chip = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 3),
            VerticalAlignment = VerticalAlignment.Center,
            Child = text,
        };
        return (chip, text);
    }

    private static Control MakeRow(Item item, int number)
    {
        var p = item.Pair;
        bool loop = item.Loop != null;
        if (p == null)
            return MakeRow(number, true, $"Loopback pair {item.Num}",
                "The pair was removed with another tool. Remove forgets the loopback.", item.Chip);
        string title = loop ? p.A.DisplayName : $"{p.A.DisplayName}   ⇄   {p.B.DisplayName}";
        var sub = new List<string>();
        if (loop)
        {
            sub.Add($"Loopback · pair {p.Num} · echo end {p.B.Id} (hidden)");
            if (item.Loop!.Wired == false) sub.Add("control lines not looped");
        }
        else
        {
            sub.Add($"Pair {p.Num} · {p.A.Id} ⇄ {p.B.Id}");
        }
        if (p.A.Parameters.GetValue("EmuBR") == "yes" || (!loop && p.B.Parameters.GetValue("EmuBR") == "yes")) sub.Add("baud rate emulation");
        if (!loop && (p.A.Parameters.GetValue("HiddenMode") == "yes" || p.B.Parameters.GetValue("HiddenMode") == "yes")) sub.Add("hidden");
        return MakeRow(number, loop, title, string.Join(" · ", sub), item.Chip);
    }

    private static Control MakeRow(int number, bool loop, string title, string subtitle, Border chip)
    {
        var num = Ui.RowNumber(number);
        var glyph = new Border
        {
            Width = 28,
            Height = 28,
            CornerRadius = new CornerRadius(6),
            Background = new SolidColorBrush(loop ? Color.FromRgb(0xE8, 0xF1, 0xFB) : Color.FromRgb(0xF0, 0xF0, 0xF0)),
            Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = loop ? "↺" : "⇄",
                FontSize = 15,
                Foreground = new SolidColorBrush(loop ? Color.FromRgb(0x00, 0x5F, 0xB8) : Color.FromRgb(0x40, 0x40, 0x40)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        var text = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = subtitle, FontSize = 12, Foreground = Ui.Muted },
            },
        };
        var row = new DockPanel { Margin = new Thickness(0, 1, 4, 1) };
        DockPanel.SetDock(num, Dock.Left);
        DockPanel.SetDock(glyph, Dock.Left);
        DockPanel.SetDock(chip, Dock.Right);
        row.Children.Add(num);
        row.Children.Add(glyph);
        row.Children.Add(chip);
        row.Children.Add(text);
        return row;
    }

    private bool Settling(PairInfo p)
    {
        if (!p.A.Settling && !p.B.Settling)
        {
            _settlingSince.Remove(p.Num);
            return false;
        }
        if (!_settlingSince.TryGetValue(p.Num, out var since)) _settlingSince[p.Num] = since = DateTime.UtcNow;
        return DateTime.UtcNow - since < SettleTimeout;
    }

    private (string Text, Color Color) PairState(PairInfo p)
    {
        var ports = new[] { p.A, p.B };
        if (Settling(p)) return ("Setting up", Orange);
        if (ports.FirstOrDefault(x => x.State == PortState.Problem) is { } bad) return ($"Problem (code {bad.ProblemCode})", Red);
        if (ports.Any(x => x.State == PortState.RestartRequired)) return ("Restart required", Orange);
        if (ports.Any(x => x.State == PortState.Disabled)) return ("Disabled", Grey);
        if (ports.Any(x => x.State == PortState.NotPresent)) return ("Not present", Grey);
        if (ports.Any(x => x.Settling)) return ("No COM number", Orange); // gave up waiting (see Settling)
        return ("Running", Green);
    }

    private void UpdateChip(Item item)
    {
        var (text, color) = item.Pair == null ? ("Pair removed", Red) : PairState(item.Pair);
        if (item.Loop != null && color == Green)
        {
            (text, color) = item.Loop.State switch
            {
                EchoState.Echoing => ("Echoing", Green),
                EchoState.Idle => ("Not echoed", Orange),
                EchoState.InUse => ("Echo port busy", Orange),
                _ => ("Missing", Red),
            };
        }
        item.ChipText.Text = text;
        item.ChipText.Foreground = new SolidColorBrush(color);
        item.Chip.Background = new SolidColorBrush(Color.FromArgb(0x1F, color.R, color.G, color.B));
    }

    private void ShowService(ServiceState st, int loopbacks)
    {
        _service = st;
        (string text, Color color, string? button) = st switch
        {
            ServiceState.Running => ("Loopback service is running", Green, "Stop"),
            ServiceState.Stopped => ("Loopback service is stopped", loopbacks > 0 ? Orange : Grey, "Start"),
            ServiceState.StartPending => ("Loopback service is starting", Orange, null),
            ServiceState.StopPending => ("Loopback service is stopping", Orange, null),
            ServiceState.NotInstalled => ("Loopback service is not installed", loopbacks > 0 ? Orange : Grey, "Install"),
            _ => ("Loopback service state unknown", Grey, null),
        };
        _serviceText.Text = text;
        _serviceDot.Fill = new SolidColorBrush(color);
        _serviceButton.Content = button ?? "…";
        _serviceButton.IsVisible = button != null;
        ToolTip.SetTip(_serviceButton, button switch
        {
            "Install" => "Install and start the service that echoes the data of the loopback ports.",
            "Start" => "Start echoing the loopback ports.",
            _ => "Stop echoing the loopback ports (the control lines stay looped).",
        });
    }

    /// <summary>Light refresh: service state and echo state of the loopback ports.</summary>
    private async Task PollAsync()
    {
        if (_busy || !IsActive || !_probe.IsCompleted) return;
        // Ports Windows is still setting up (e.g. added with another tool): reload them until they are ready.
        if (_items.Any(i => i.Pair is { } p && Settling(p)))
        {
            await RefreshAsync();
            return;
        }
        var loops = _items.Where(i => i.Loop != null && i.Pair != null).ToList();
        try
        {
            var task = Task.Run(() =>
            {
                var s = LoopbackService.Query();
                var e = loops.Select(i =>
                {
                    var state = Loopback.Probe(i.Loop!.EchoPort);
                    return state == EchoState.InUse && s == ServiceState.Running ? EchoState.Echoing : state;
                }).ToList();
                return (s, e);
            });
            _probe = task;
            var (st, states) = await task;
            if (_busy) return;
            for (int k = 0; k < loops.Count; k++)
            {
                var item = loops[k];
                int idx = _items.IndexOf(item);
                if (idx < 0) continue;
                _items[idx] = item with { Loop = item.Loop! with { State = states[k] } };
                UpdateChip(_items[idx]);
            }
            ShowService(st, _items.Count(i => i.Loop != null));
        }
        catch (Exception e) when (e is Win32Exception or IOException)
        {
        }
    }

    // ------------------------------------------------------------------ actions

    private static string PortArg(string name) => name == "-" ? "-" : "PortName=" + name;

    private async Task AddPairAsync()
    {
        var dlg = new AddPairDialog();
        if (!await dlg.RunAsync(this)) return;
        // Read the dialog on the UI thread; the work runs on a worker thread (no control access there).
        // COM<n> names are installed as COM# and renamed, so the ports are listed under "Ports (COM & LPT)".
        var (portA, realA) = Com0comSetup.PortsClassName(dlg.PortA);
        var (portB, realB) = Com0comSetup.PortsClassName(dlg.PortB);
        if (realA != null && realA.Equals(realB, StringComparison.OrdinalIgnoreCase))
        {
            await MessageDialog.ShowAsync(this, $"The same port name {realA} is given for both ports.", Buttons.Ok, DialogKind.Error);
            return;
        }
        int n = await Work("Adding a port pair", s =>
        {
            if (!s.IsComNameFree(realA) || !s.IsComNameFree(realB)) return -1;
            if ((C0C.IsComClass(portA) || C0C.IsComClass(portB)) && !s.EnsureComClassInf()) return -1;
            var reserved = s.ReserveComNames([realA, realB]);
            try
            {
                int num = s.InstallPair(-1, PortArg(portA), PortArg(portB));
                if (num >= 0) s.AssignComNames(num, realA, realB, reserved);
                if (num >= 0) s.WaitPairReady(num);
                return num;
            }
            finally
            {
                s.ReleaseComNames(reserved);
            }
        }, -1);
        await AfterChangeAsync(n >= 0 ? n : null);
    }

    private async Task AddLoopbackAsync()
    {
        var dlg = new AddLoopbackDialog();
        if (!await dlg.RunAsync(this)) return;
        string? exe = ServiceExe();
        if (exe == null) return;
        var names = dlg.Names;
        string? extra = dlg.EmulateBaudRate ? "EmuBR=yes" : null;
        string what = names.Count == 1 ? "Adding a loopback port" : $"Adding {names.Count} loopback ports";
        var batch = names.Count > 1 ? BeginBatch() : default;
        bool cancelled = false;
        (int, int, List<string>) outcome;
        try
        {
            outcome = await Work(what, s =>
            {
                var nums = names.Count == 1
                    ? [Loopback.Add(s, -1, names[0], extra)]
                    : Loopback.AddMany(s, names, extra, batch.Progress, batch.Token);
                cancelled = batch.Token.IsCancellationRequested;
                return Finish(s, nums);
            }, (-1, 0, new List<string>()));
        }
        finally
        {
            if (names.Count > 1) EndBatch();
        }
        var (n, added, wrong) = outcome;
        await AfterChangeAsync(n >= 0 ? n : null); // the new ports are in the list behind the result boxes
        _refresh.Focus(); // not the list: focusing it can select its first row
        if (cancelled && added < names.Count)
            await MessageDialog.ShowAsync(this, $"Cancelled. Added {added} of {names.Count} loopback ports; the rest were not added.",
                Buttons.Ok, DialogKind.Info);
        else if (added > 0 && added < names.Count)
            await MessageDialog.ShowAsync(this, $"Only {added} of {names.Count} loopback ports were added; see Show log.",
                Buttons.Ok, DialogKind.Warning);
        if (wrong.Count > 0)
            await MessageDialog.ShowAsync(this,
                "Windows did not let these ports be renamed:\n\n" + string.Join("\n", wrong.Take(12)) +
                (wrong.Count > 12 ? $"\n… (+{wrong.Count - 12})" : "") + "\n\nSelect the port and use Edit to rename it.",
                Buttons.Ok, DialogKind.Warning);

        // Service, echo check and the ports that kept a temporary COM number (worker thread).
        (int, int, List<string>) Finish(Com0comSetup s, List<int> nums)
        {
            nums.RemoveAll(x => x < 0);
            if (nums.Count == 0) return (-1, 0, new List<string>());
            Dispatcher.UIThread.Post(() => _status.Text = "Starting the loopback service…");
            EnsureService(exe);
            foreach (int num in nums) Loopback.WaitEchoing(num, TimeSpan.FromSeconds(10));
            // nums are in the order of names; report ports that kept the temporary number Windows gave them.
            var infos = Loopback.List(s);
            var wrongNames = new List<string>();
            for (int i = 0; i < nums.Count; i++)
            {
                if (Com0comSetup.PortsClassName(names[i]).RealName is not { } wanted) continue;
                string? got = infos.FirstOrDefault(l => l.Num == nums[i])?.PortName;
                if (!wanted.Equals(got, StringComparison.OrdinalIgnoreCase))
                    wrongNames.Add($"{wanted} is {got ?? "not numbered"} (pair {nums[i]})");
            }
            return (nums[0], nums.Count, wrongNames);
        }
    }

    private async Task EditAsync()
    {
        if (_busy || Selected is not { Pair: { } pair } item) return;
        var dlg = new EditPairDialog(pair, item.Loop != null);
        if (!await dlg.RunAsync(this)) return;
        string? a = dlg.Changes(true), b = dlg.Changes(false);
        string? realA = dlg.RealName(true), realB = dlg.RealName(false);
        if (realA != null && realA.Equals(realB, StringComparison.OrdinalIgnoreCase))
        {
            await MessageDialog.ShowAsync(this, $"The same port name {realA} is given for both ports.", Buttons.Ok, DialogKind.Error);
            return;
        }
        if (a == null && b == null) return;
        int num = item.Num;
        await Work($"Changing pair {num}", s =>
        {
            if (!s.IsComNameFree(realA) || !s.IsComNameFree(realB)) return false;
            if ((realA != null || realB != null) && !s.EnsureComClassInf()) return false;
            bool ok = true;
            if (a != null) ok &= s.ChangePort(C0C.PortId(true, num), a);
            if (b != null) ok &= s.ChangePort(C0C.PortId(false, num), b);
            if (ok) ok = s.AssignComNames(num, realA, realB);
            return ok;
        }, false);
        await AfterChangeAsync(num);
    }

    private async Task RemoveAsync()
    {
        var items = SelectedItems;
        if (_busy || items.Count == 0) return;
        string question;
        if (items is [var item])
        {
            var p = item.Pair;
            string what = p == null ? $"the leftover loopback pair {item.Num}"
                : item.Loop != null ? $"the loopback port {p.A.DisplayName}"
                : $"the pair {p.A.DisplayName} ⇄ {p.B.DisplayName}";
            question = $"Remove {what}?";
        }
        else
        {
            int loops = items.Count(i => i.Loop != null);
            string kinds = loops == items.Count ? $"{items.Count} loopback ports"
                : loops == 0 ? $"{items.Count} pairs"
                : $"{items.Count - loops} pairs and {loops} loopback ports";
            var names = items.Select(i => i.Pair?.A.DisplayName ?? $"pair {i.Num}").ToList();
            string list = string.Join(", ", names.Take(12)) + (names.Count > 12 ? $", … (+{names.Count - 12})" : "");
            question = $"Remove {kinds}?\n\n{list}";
        }
        if (!await MessageDialog.ConfirmAsync(this, question, DialogKind.Warning)) return;
        var nums = items.Select(i => i.Num).ToList();
        string status = nums.Count == 1 ? $"Removing pair {nums[0]}" : $"Removing {nums.Count} pairs";
        BatchResult? r;
        if (nums.Count == 1)
        {
            r = await Work<BatchResult?>(status, s => Loopback.RemoveMany(s, nums), null);
        }
        else
        {
            var (token, progress) = BeginBatch();
            try { r = await Work<BatchResult?>(status, s => Loopback.RemoveMany(s, nums, progress, null, token), null); }
            finally { EndBatch(); }
        }
        // Reload first and move the focus off the Remove button: the removed rows must not be selected behind the
        // result box, where the Enter that closes it could press Remove again.
        await RefreshAsync();
        _refresh.Focus(); // not the list: focusing it can select its first row
        if (r is { Cancelled: true } c)
            await MessageDialog.ShowAsync(this, $"Cancelled. Removed {c.Done} of {nums.Count}; {c.Skipped} left as they were.",
                Buttons.Ok, DialogKind.Info);
        else if (r is { } d && d.Done < nums.Count && nums.Count > 1)
            await MessageDialog.ShowAsync(this, $"Only {d.Done} of {nums.Count} pairs were removed; see Show log.",
                Buttons.Ok, DialogKind.Warning);
        await CheckRebootAsync();
    }

    private async Task ScanPortsAsync()
    {
        if (_busy) return;
        await WaitProbe();
        await new SerialWindow(_setup, AppendLog).ShowDialog(this);
        await RefreshAsync();
    }

    private async Task ServiceButtonAsync()
    {
        switch (_service)
        {
            case ServiceState.NotInstalled:
                if (ServiceExe() is { } exe) await Work("Installing the loopback service", _ => { EnsureService(exe); return true; }, false);
                break;
            case ServiceState.Stopped:
                await Work("Starting the loopback service", _ => { LoopbackService.Start(); return true; }, false);
                break;
            case ServiceState.Running:
                await Work("Stopping the loopback service", _ => { LoopbackService.Stop(); return true; }, false);
                break;
        }
        await RefreshAsync();
    }

    /// <summary>The service runs "setupcn loopback service-run"; setupcn.exe must sit next to this program.</summary>
    private string? ServiceExe()
    {
        string exe = Path.Combine(AppContext.BaseDirectory, "setupcn.exe");
        if (File.Exists(exe)) return exe;
        _ = MessageDialog.ShowAsync(this, $"setupcn.exe was not found in {AppContext.BaseDirectory}.\nThe loopback service runs setupcn.exe.",
            Buttons.Ok, DialogKind.Error);
        return null;
    }

    private static void EnsureService(string exe)
    {
        var st = LoopbackService.Query();
        if (st == ServiceState.Running) return;
        if (st == ServiceState.NotInstalled) LoopbackService.Install(exe);
        LoopbackService.Start();
    }

    private async Task AfterChangeAsync(int? select)
    {
        await CheckRebootAsync();
        await RefreshAsync();
        if (select is int n && _items.Any(i => i.Num == n)) Select(new HashSet<int> { n });
    }

    /// <summary>Selects the rows of the given pairs, or the first row when none of them is listed.</summary>
    private void Select(IReadOnlySet<int> nums)
    {
        _list.Selection.BeginBatchUpdate();
        try
        {
            _list.Selection.Clear();
            int selected = 0; // Selection.Count isn't up to date inside a batch update
            for (int i = 0; i < _items.Count; i++)
                if (nums.Contains(_items[i].Num))
                {
                    _list.Selection.Select(i);
                    selected++;
                }
            if (selected == 0 && _items.Count > 0) _list.Selection.Select(0);
        }
        finally
        {
            _list.Selection.EndBatchUpdate();
        }
    }

    private MenuFlyout BuildMenu()
    {
        MenuItem Item(string header, Func<Task> action)
        {
            var m = new MenuItem { Header = header };
            m.Click += async (_, _) => await action();
            return m;
        }
        Func<Task> Run(string status, Func<Com0comSetup, bool> op) => async () =>
        {
            await Work(status, s =>
            {
                bool ok = op(s);
                if (ok) s.WaitForInstallCompletion(30, false);
                return ok;
            }, false);
            await CheckRebootAsync();
            await RefreshAsync();
        };

        var driver = new MenuItem { Header = "Driver" };
        driver.Items.Add(Item("Update driver", Run("Updating driver", s => s.Update())));
        driver.Items.Add(Item("Reload driver", Run("Reloading driver", s => s.Reload())));
        driver.Items.Add(new Separator());
        driver.Items.Add(Item("Enable all ports", Run("Enabling", s => s.EnableAll())));
        driver.Items.Add(Item("Disable all ports", Run("Disabling", s => s.DisableAll())));
        driver.Items.Add(new Separator());
        driver.Items.Add(Item("Clean old INF files", Run("Cleaning INF files", s => s.InfClean())));
        driver.Items.Add(Item("Update friendly names", Run("Updating friendly names", s => s.UpdateFriendlyNames(true))));
        driver.Items.Add(new Separator());
        driver.Items.Add(Item("Uninstall everything...", async () =>
        {
            if (await MessageDialog.ConfirmAsync(this,
                    "Remove the loopback service, all port pairs and the com0com driver?", DialogKind.Warning))
            {
                await Run("Uninstalling", s =>
                {
                    LoopbackService.Uninstall();
                    Loopback.UnregisterAll();
                    return s.Uninstall();
                })();
            }
        }));

        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        var classic = Path.Combine(AppContext.BaseDirectory, "setupg.exe");
        if (File.Exists(classic))
        {
            menu.Items.Add(Item("Classic window (setupg)", () =>
            {
                Process.Start(new ProcessStartInfo(classic) { UseShellExecute = true });
                return Task.CompletedTask;
            }));
            menu.Items.Add(new Separator());
        }
        menu.Items.Add(driver);
        menu.Items.Add(Item("Device Manager", () =>
        {
            Process.Start(new ProcessStartInfo("devmgmt.msc") { UseShellExecute = true });
            return Task.CompletedTask;
        }));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Show log", () => { ShowLog(); return Task.CompletedTask; }));
        menu.Items.Add(Item("Loopback service log", () =>
        {
            if (File.Exists(LoopbackService.LogPath))
                Process.Start(new ProcessStartInfo(LoopbackService.LogPath) { UseShellExecute = true });
            else
                _ = MessageDialog.ShowInfoAsync(this, "The loopback service hasn't written a log yet.");
            return Task.CompletedTask;
        }));
        menu.Items.Add(Item("About", () => MessageDialog.ShowInfoAsync(this,
            $"NewVirtualSerial {BuildInfo.Version}\n\n" +
            "NewVirtualSerial by Big Mouse\n" +
            "Virtual serial port pairs and loopback ports for the com0com driver. A hobby project, no warranty.\n" +
            $"Driver directory: {_setup.Options.InfDirectory}\n\n" +
            "This program: GNU GPL v3 or later.\n" +
            "com0com driver Copyright (c) 2004-2012 Vyacheslav Frolov, GPL v2 or later.", "About")));
        return menu;
    }

    // ------------------------------------------------------------------ work, log, reboot

    /// <summary>
    /// Shows the progress bar and Cancel for a batch. Returns the token and the progress callback (callable from the
    /// worker thread) to pass to the batch; <see cref="EndBatch"/> hides them again.
    /// </summary>
    private (CancellationToken Token, Action<int, int, string> Progress) BeginBatch()
    {
        var cts = _cts = new CancellationTokenSource();
        var token = cts.Token;
        _progress.Maximum = 1;
        _progress.Value = 0;
        _batchText.Text = "";
        _cancel.IsEnabled = true;
        _progressRow.IsVisible = true;
        return (token, (done, total, step) => Dispatcher.UIThread.Post(() =>
        {
            if (_cts != cts) return; // late update of a finished batch
            _progress.Maximum = Math.Max(total, 1);
            _progress.Value = done;
            bool entry = step.StartsWith("Adding ", StringComparison.Ordinal) ||
                         step.StartsWith("Removing ", StringComparison.Ordinal) ||
                         step.StartsWith("Numbering ", StringComparison.Ordinal);
            _batchText.Text = step switch
            {
                "Done" => "Done",
                "Cancelled" => $"Cancelled after {done} of {total}",
                _ when token.IsCancellationRequested => "Stopping after the current entry…",
                _ when entry => $"{Math.Min(done + 1, total)} of {total}: {step}…",
                _ => step + "…",
            };
        }));
    }

    private void EndBatch()
    {
        _cts?.Dispose();
        _cts = null;
        _progressRow.IsVisible = false;
    }

    private void RequestCancel()
    {
        if (_cts == null || _cts.IsCancellationRequested) return;
        _cts.Cancel();
        _cancel.IsEnabled = false;
        _batchText.Text = "Stopping after the current entry…";
    }

    private async Task<T> Work<T>(string status, Func<Com0comSetup, T> op, T failed)
    {
        _busy = true;
        UpdateButtons();
        Cursor = new Cursor(StandardCursorType.Wait);
        _status.Text = status + "…";
        AppendLog($"\n=== {status} ===\n");
        try
        {
            await WaitProbe();
            return await Task.Run(() => op(_setup));
        }
        catch (Exception e)
        {
            AppendLog($"ERROR: {e.Message}\n");
            await MessageDialog.ShowAsync(this, e.Message, Buttons.Ok, DialogKind.Error);
            return failed;
        }
        finally
        {
            _busy = false;
            Cursor = Cursor.Default;
            _status.Text = "";
            UpdateButtons();
        }
    }

    private async Task WaitProbe()
    {
        try { await _probe; }
        catch (Exception) { /* reported by whoever started it */ }
    }

    private async Task CheckRebootAsync()
    {
        if (!_setup.RebootRequired || _rebootAsked) return;
        _rebootAsked = true;
        if (await MessageDialog.ShowAsync(this, "A reboot is required to complete the operation.\nRestart Windows now?",
                Buttons.YesNo, DialogKind.Question) == Choice.Yes)
        {
            Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 0") { CreateNoWindow = true, UseShellExecute = false });
        }
    }

    internal void AppendLog(string text)
    {
        text = text.ReplaceLineEndings("\n");
        _logText.Append(text);
        _logWindow?.Append(text);
    }

    private void ShowLog()
    {
        if (_logWindow == null)
        {
            _logWindow = new LogWindow(_logText.ToString());
            _logWindow.Closed += (_, _) => _logWindow = null;
            _logWindow.Show(this);
        }
        else
        {
            _logWindow.Activate();
        }
    }
}
