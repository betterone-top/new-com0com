using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Com0com.Core;

namespace Com0com.Setupgn;

/// <summary>
/// "Scan ports": every serial port Windows knows (USB adapters, built-in ports, modems; com0com ports are in the
/// main list), including hidden ones that were installed before but are not plugged in now, and COM numbers
/// reserved without a device. Hidden devices can be removed (the way "devcon remove @id" does it) and unused
/// numbers released, with a progress bar. Connected devices are never removed.
/// </summary>
internal sealed class SerialWindow : Window
{
    private static readonly Color Green = Color.FromRgb(0x10, 0x7C, 0x10);
    private static readonly Color Orange = Color.FromRgb(0xB3, 0x6B, 0x00);
    private static readonly Color Red = Color.FromRgb(0xC4, 0x2B, 0x1C);

    private readonly Com0comSetup _setup;
    private readonly Action<string> _log;
    private readonly ListBox _list = new() { Background = Brushes.Transparent, SelectionMode = SelectionMode.Multiple };
    private readonly TextBlock _summary = new() { Foreground = Ui.Muted, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _selectHidden = Ui.Button("Select hidden & unused");
    private readonly Button _remove = Ui.Button("Remove", accent: true);
    private readonly Button _refresh = new() { Content = "⟳", MinWidth = 36, HorizontalContentAlignment = HorizontalAlignment.Center };
    private readonly ProgressBar _progress = new() { Minimum = 0, Height = 6, MinWidth = 0, IsVisible = false, Margin = new Thickness(0, 6, 0, 0) };
    private readonly TextBlock _status = new() { Foreground = Ui.Muted, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Button _cancel = Ui.Button("Cancel");
    private List<SerialDevice> _items = [];
    private ObservableCollection<Control> _rows = [];
    private readonly List<TextBlock> _numbers = []; // row number of each row, kept in step with _rows
    private bool _busy;

    /// <summary>Set while removing; Cancel / Esc / closing the window stop after the current entry.</summary>
    private CancellationTokenSource? _cts;

    public SerialWindow(Com0comSetup setup, Action<string> log)
    {
        _setup = setup;
        _log = log;
        Title = "Serial ports";
        Icon = App.Icon;
        Width = 760;
        Height = 520;
        MinWidth = 600;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        // ---- top
        ToolTip.SetTip(_selectHidden, "Select all hidden devices and unused COM numbers.");
        ToolTip.SetTip(_refresh, "Scan again (F5)");
        _selectHidden.Click += (_, _) => SelectRemovable();
        _remove.Click += async (_, _) => await RemoveAsync();
        _refresh.Click += async (_, _) => await ScanAsync();
        var intro = new TextBlock
        {
            Text = "Serial ports of all drivers, including hidden ones: installed before but not plugged in now. " +
                   "Their COM numbers stay taken until they are removed. com0com ports are in the main window.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = Ui.Muted,
            Margin = new Thickness(0, 0, 0, 10),
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _remove, _selectHidden } };
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _summary, _refresh } };
        var toolbar = new DockPanel();
        DockPanel.SetDock(right, Dock.Right);
        toolbar.Children.Add(right);
        toolbar.Children.Add(buttons);
        var top = new StackPanel { Margin = new Thickness(16, 14, 16, 10), Children = { intro, toolbar } };

        // ---- list
        _list.SelectionChanged += (_, _) => UpdateButtons();
        var listBorder = new Border
        {
            BorderBrush = Ui.Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Background = Brushes.White,
            Margin = new Thickness(16, 0, 16, 12),
            ClipToBounds = true,
            Child = _list,
        };

        // ---- status / progress
        _status.Text = IdleText;
        _cancel.IsVisible = false;
        _cancel.Margin = new Thickness(12, 0, 0, 0);
        _cancel.VerticalAlignment = VerticalAlignment.Center;
        ToolTip.SetTip(_cancel, "Stop after the current entry. What is removed by then stays removed.");
        _cancel.Click += (_, _) => RequestCancel();
        var footerRow = new DockPanel();
        DockPanel.SetDock(_cancel, Dock.Right);
        footerRow.Children.Add(_cancel);
        footerRow.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _status, _progress } });
        var footer = new Border { Background = Ui.Footer, Padding = new Thickness(16, 10), Child = footerRow };

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(footer);
        root.Children.Add(listBorder);
        Content = root;

        KeyDown += async (_, e) =>
        {
            if (e.Key == Key.F5) await ScanAsync();
            else if (e.Key == Key.Escape && _cts != null) RequestCancel();
            else if (e.Key == Key.Escape && !_busy) Close();
            else if (e.Key == Key.Delete && _list.IsKeyboardFocusWithin) await RemoveAsync();
            else if (e.Key == Key.A && e.KeyModifiers == KeyModifiers.Control && _list.IsKeyboardFocusWithin && !_busy)
            {
                _list.SelectAll();
                e.Handled = true;
            }
        };
        Closing += (_, e) =>
        {
            if (!_busy) return;
            e.Cancel = true; // closing in the middle asks to stop; the window can be closed once it has
            RequestCancel();
        };
        Opened += async (_, _) => await ScanAsync();
        UpdateButtons();
    }

    private const string IdleText = "Connected devices are never removed. Removing a hidden device also frees its COM number.";

    private List<SerialDevice> Selected =>
        _list.Selection.SelectedIndexes.Where(i => i >= 0 && i < _items.Count).Order().Select(i => _items[i]).ToList();

    private void UpdateButtons()
    {
        int removable = Selected.Count(d => d.Removable);
        _remove.IsEnabled = removable > 0 && !_busy;
        _remove.Content = removable > 1 ? $"Remove ({removable})" : "Remove";
        _selectHidden.IsEnabled = _items.Any(d => d.Removable) && !_busy;
        _refresh.IsEnabled = !_busy;
        // Not IsEnabled: a disabled list greys out, which flickers at the start and end of every operation.
        _list.IsHitTestVisible = !_busy;
        if (!_busy) UpdateSummary();
    }

    /// <summary>"8 connected · 2 hidden · 1 unused number · 3 selected" above the list.</summary>
    private void UpdateSummary()
    {
        int connected = _items.Count(d => d.State == SerialState.Connected);
        int hidden = _items.Count(d => d.State == SerialState.Hidden);
        int unused = _items.Count(d => d.State == SerialState.NumberOnly);
        int selected = _list.Selection.SelectedIndexes.Count;
        _summary.Text = $"{connected} connected · {hidden} hidden · {Ui.Count(unused, "unused number", "unused numbers")}" +
                        (selected > 1 ? $" · {selected} selected" : "");
    }

    private void SelectRemovable()
    {
        _list.Selection.BeginBatchUpdate();
        try
        {
            _list.Selection.Clear();
            for (int i = 0; i < _items.Count; i++)
                if (_items[i].Removable) _list.Selection.Select(i);
        }
        finally
        {
            _list.Selection.EndBatchUpdate();
        }
        _list.Focus();
    }

    // ------------------------------------------------------------------ scan

    /// <param name="inPlace">
    /// After removing: only take the rows that are gone out of the list (no rebuild, no flicker, the scroll
    /// position stays). The list is rebuilt only if the scan found something new or changed.
    /// </param>
    private async Task ScanAsync(bool inPlace = false)
    {
        if (_busy) return;
        _busy = true;
        UpdateButtons();
        _summary.Text = "Scanning…";
        try
        {
            var fresh = await Task.Run(() => SerialPorts.Scan(_setup));
            if (!inPlace || !RemoveGoneRows(fresh))
            {
                _items = fresh;
                _numbers.Clear();
                _rows = new ObservableCollection<Control>(fresh.Select((d, i) =>
                {
                    var num = Ui.RowNumber(i + 1);
                    _numbers.Add(num);
                    return MakeRow(d, num);
                }));
                _list.ItemsSource = _rows;
            }
        }
        catch (Exception e)
        {
            _summary.Text = "";
            await MessageDialog.ShowAsync(this, e.Message, Buttons.Ok, DialogKind.Error);
        }
        finally
        {
            _busy = false;
            UpdateButtons();
        }
    }

    private static string RowKey(SerialDevice d) => d.InstanceId ?? "#" + d.PortName;

    /// <summary>
    /// Drops the rows that are not in <paramref name="fresh"/> any more. Returns false (rebuild needed) if
    /// <paramref name="fresh"/> has entries the list doesn't, or an entry changed its state.
    /// </summary>
    private bool RemoveGoneRows(List<SerialDevice> fresh)
    {
        var now = fresh.ToDictionary(RowKey, d => d.State);
        var old = _items.Select(RowKey).ToHashSet();
        if (now.Keys.Any(k => !old.Contains(k))) return false;
        if (_items.Any(d => now.TryGetValue(RowKey(d), out var st) && st != d.State)) return false;
        for (int i = _items.Count - 1; i >= 0; i--)
        {
            if (now.ContainsKey(RowKey(_items[i]))) continue;
            _items.RemoveAt(i);
            _rows.RemoveAt(i);
            _numbers.RemoveAt(i);
        }
        // Renumber the rows that stay (only their number text changes).
        for (int i = 0; i < _numbers.Count; i++)
        {
            string n = (i + 1).ToString(CultureInfo.InvariantCulture);
            if (_numbers[i].Text != n) _numbers[i].Text = n;
        }
        return true;
    }

    private static Control MakeRow(SerialDevice d, TextBlock number)
    {
        var (state, color) = d.State switch
        {
            SerialState.Connected when d.ProblemCode != 0 => ($"Problem (code {d.ProblemCode})", Red),
            SerialState.Connected => ("Connected", Green),
            SerialState.Hidden => ("Hidden", Orange),
            _ => ("Unused number", Orange),
        };
        var sub = new List<string>();
        if (d.State == SerialState.Hidden && (d.LastRemoval ?? d.LastArrival) is { } seen)
            sub.Add("last connected " + seen.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
        if (d.State == SerialState.NumberOnly) sub.Add("Windows won't give this number to a new port");
        if (d.InstanceId != null) sub.Add(d.InstanceId);

        var chipText = new TextBlock { Text = state, FontSize = 12, Foreground = new SolidColorBrush(color) };
        var chip = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 3),
            VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Color.FromArgb(0x1F, color.R, color.G, color.B)),
            Child = chipText,
        };
        var name = new TextBlock
        {
            Text = d.PortName ?? "—",
            FontSize = 14,
            FontWeight = FontWeight.SemiBold,
            Width = 76,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = d.State == SerialState.Connected ? Brushes.Black : Ui.Muted,
        };
        var text = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = d.Description, FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock
                {
                    Text = string.Join(" · ", sub),
                    FontSize = 12,
                    Foreground = Ui.Muted,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                },
            },
        };
        var row = new DockPanel { Margin = new Thickness(0, 1, 4, 1) };
        DockPanel.SetDock(number, Dock.Left);
        DockPanel.SetDock(name, Dock.Left);
        DockPanel.SetDock(chip, Dock.Right);
        chip.Margin = new Thickness(10, 0, 0, 0);
        row.Children.Add(number);
        row.Children.Add(name);
        row.Children.Add(chip);
        row.Children.Add(text);
        return row;
    }

    // ------------------------------------------------------------------ remove

    private async Task RemoveAsync()
    {
        if (_busy) return;
        var chosen = Selected.Where(d => d.Removable).ToList();
        if (chosen.Count == 0) return;
        int skipped = Selected.Count - chosen.Count;

        int hidden = chosen.Count(d => d.State == SerialState.Hidden), numbers = chosen.Count - hidden;
        var what = new List<string>();
        if (hidden > 0) what.Add(hidden == 1 ? "remove 1 hidden device" : $"remove {hidden} hidden devices");
        if (numbers > 0) what.Add(numbers == 1 ? "release 1 unused COM number" : $"release {numbers} unused COM numbers");
        string ask = string.Join(" and ", what);
        var names = chosen.Select(d => d.PortName ?? d.Description).ToList();
        string list = string.Join(", ", names.Take(12)) + (names.Count > 12 ? $", … (+{names.Count - 12})" : "");
        string question = $"{char.ToUpperInvariant(ask[0])}{ask[1..]}?\n\n{list}";
        if (skipped > 0) question += $"\n\n{skipped} connected device(s) in the selection are left alone.";
        if (!await MessageDialog.ConfirmAsync(this, question, DialogKind.Warning)) return;

        _busy = true;
        UpdateButtons();
        Cursor = new Cursor(StandardCursorType.Wait);
        _progress.Value = 0;
        _progress.Maximum = 1;
        _progress.IsVisible = true;
        _status.Text = "Removing…";
        void Log(string s) => Dispatcher.UIThread.Post(() => _log(s));
        Log("\n=== Removing serial port devices ===\n");
        SerialCleanResult? result = null;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _cancel.IsEnabled = true;
        _cancel.IsVisible = true;
        try
        {
            result = await Task.Run(() => SerialPorts.Remove(_setup, chosen, Log, (done, total, step) =>
                Dispatcher.UIThread.Post(() =>
                {
                    _progress.Maximum = Math.Max(total, 1);
                    _progress.Value = done;
                    _status.Text = step switch
                    {
                        "Done" => "Done",
                        "Cancelled" => $"Cancelled after {done} of {total}",
                        "Checking" => token.IsCancellationRequested ? "Stopping… checking what was removed" : "Checking…",
                        _ when token.IsCancellationRequested => "Stopping after the current entry…",
                        _ => $"{done + 1} of {total}: {step}…",
                    };
                }), token));
        }
        catch (Exception e)
        {
            Log($"ERROR: {e.Message}\n");
            await MessageDialog.ShowAsync(this, e.Message, Buttons.Ok, DialogKind.Error);
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            _cancel.IsVisible = false;
            _busy = false;
            Cursor = Cursor.Default;
            UpdateButtons();
        }
        // Let the posted progress updates run first, so the bar shows the finished state behind the result box.
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        // Take the handled rows out before the result box: otherwise they are still selected behind it and the
        // Enter that closes the box can press Remove again.
        await ScanAsync(inPlace: true);
        _refresh.Focus(); // not the list: focusing it can select its first row
        if (result != null)
        {
            string msg = result.Summary;
            if (result.AfterReboot.Count > 0)
                msg += "\n\nRemoved when Windows restarts:\n" + string.Join("\n", result.AfterReboot.Take(12));
            if (result.Failed.Count > 0)
                msg += "\n\nNot removed:\n" + string.Join("\n", result.Failed.Take(12)) + "\n\nSee Show log in the main window.";
            await MessageDialog.ShowAsync(this, msg, Buttons.Ok,
                result.Failed.Count > 0 || result.AfterReboot.Count > 0 ? DialogKind.Warning : DialogKind.Info);
        }
        _progress.IsVisible = false;
        _status.Text = IdleText;
    }

    private void RequestCancel()
    {
        if (_cts == null || _cts.IsCancellationRequested) return;
        _cts.Cancel();
        _cancel.IsEnabled = false;
        _status.Text = "Stopping after the current entry…";
    }
}
