using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Com0com.Core;

namespace Com0com.Setupgn;

internal enum DialogKind { Info, Question, Warning, Error }

internal static class Ui
{
    public static readonly IBrush Muted = new SolidColorBrush(Color.FromRgb(0x5F, 0x63, 0x68));
    public static readonly IBrush Footer = new SolidColorBrush(Color.FromRgb(0xF3, 0xF3, 0xF3));
    public static readonly IBrush Line = new SolidColorBrush(Color.FromRgb(0xE1, 0xE1, 0xE1));

    public static Button Button(string text, bool accent = false, bool isDefault = false, bool isCancel = false)
    {
        var b = new Button
        {
            Content = text,
            MinWidth = 88,
            IsDefault = isDefault,
            IsCancel = isCancel,
            HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        if (accent) b.Classes.Add("accent");
        return b;
    }

    /// <summary>Content area above a grey footer with right-aligned buttons.</summary>
    public static Control Frame(Control body, params Button[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        foreach (var b in buttons) row.Children.Add(b);
        var footer = new Border { Background = Footer, Padding = new Thickness(20, 12), Child = row };
        var root = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        root.Children.Add(new Border { Padding = new Thickness(20, 18, 20, 16), Child = body });
        return root;
    }

    public static TextBlock Label(string text, double top = 0) =>
        new() { Text = text, Margin = new Thickness(0, top, 0, 4) };

    /// <summary>Row number shown at the left of a list row.</summary>
    public static TextBlock RowNumber(int n) => new()
    {
        Text = n.ToString(System.Globalization.CultureInfo.InvariantCulture),
        Width = 34,
        FontSize = 12,
        Foreground = Muted,
        TextAlignment = TextAlignment.Right,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(0, 0, 10, 0),
    };

    /// <summary>"1 pair" / "3 pairs".</summary>
    public static string Count(int n, string one, string many) => n == 1 ? $"1 {one}" : $"{n} {many}";

    public static TextBlock Hint(string text) =>
        new() { Text = text, Foreground = Muted, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
}

/// <summary>Simple modal message box (Avalonia has none built in).</summary>
internal sealed class MessageDialog : Window
{
    private Choice _result = Choice.None;

    private MessageDialog(string message, string title, IEnumerable<(string Text, Choice Value, bool IsDefault, bool IsCancel)> buttons, DialogKind kind)
    {
        Title = title;
        Icon = App.Icon;
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        MinWidth = 360;
        MaxWidth = 640;

        var (glyph, color) = kind switch
        {
            DialogKind.Error => ("✖", Color.FromRgb(0xC4, 0x2B, 0x1C)),
            DialogKind.Warning => ("!", Color.FromRgb(0xC1, 0x7D, 0x00)),
            DialogKind.Question => ("?", Color.FromRgb(0x00, 0x5F, 0xB8)),
            _ => ("i", Color.FromRgb(0x00, 0x5F, 0xB8)),
        };
        var badge = new Border
        {
            Width = 32,
            Height = 32,
            CornerRadius = new CornerRadius(16),
            Background = new SolidColorBrush(color),
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock
            {
                Text = glyph,
                Foreground = Brushes.White,
                FontWeight = FontWeight.Bold,
                FontSize = 16,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        var text = new SelectableTextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(14, 0, 0, 0),
        };
        var body = new DockPanel();
        DockPanel.SetDock(badge, Dock.Left);
        body.Children.Add(badge);
        body.Children.Add(text);

        var list = new List<Button>();
        foreach (var (caption, value, isDefault, isCancel) in buttons)
        {
            var b = Ui.Button(caption, accent: isDefault, isDefault: isDefault, isCancel: isCancel);
            b.Click += (_, _) =>
            {
                _result = value;
                Close();
            };
            list.Add(b);
        }
        Content = Ui.Frame(body, [.. list]);
    }

    private static IEnumerable<(string, Choice, bool, bool)> ButtonsFor(Buttons buttons) => buttons switch
    {
        Buttons.Ok => [("OK", Choice.Ok, true, true)],
        Buttons.OkCancel => [("OK", Choice.Ok, true, false), ("Cancel", Choice.Cancel, false, true)],
        Buttons.YesNo => [("Yes", Choice.Yes, true, false), ("No", Choice.No, false, true)],
        Buttons.RetryCancel => [("Retry", Choice.Retry, true, false), ("Cancel", Choice.Cancel, false, true)],
        _ => [("Cancel", Choice.Cancel, false, true), ("Try Again", Choice.TryAgain, true, false), ("Continue", Choice.Continue, false, false)],
    };

    /// <summary>Shows a modal box; closing it with the window button counts as Cancel (or No / OK).</summary>
    public static async Task<Choice> ShowAsync(Window owner, string message, Buttons buttons, DialogKind kind, string title = "NewVirtualSerial")
    {
        var dlg = new MessageDialog(message, title, ButtonsFor(buttons), kind);
        await dlg.ShowDialog(owner);
        if (dlg._result != Choice.None) return dlg._result;
        return buttons switch
        {
            Buttons.Ok => Choice.Ok,
            Buttons.YesNo => Choice.No,
            _ => Choice.Cancel,
        };
    }

    public static Task ShowInfoAsync(Window owner, string message, string title = "NewVirtualSerial") =>
        ShowAsync(owner, message, Buttons.Ok, DialogKind.Info, title);

    public static async Task<bool> ConfirmAsync(Window owner, string message, DialogKind kind = DialogKind.Question) =>
        await ShowAsync(owner, message, Buttons.OkCancel, kind) == Choice.Ok;
}

/// <summary>Base for the small input dialogs: returns true on OK.</summary>
internal abstract class FormDialog : Window
{
    private bool _ok;

    protected FormDialog(string title)
    {
        Title = title;
        Icon = App.Icon;
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = 440;
    }

    protected void Build(Control body, string okText)
    {
        var ok = Ui.Button(okText, accent: true, isDefault: true);
        var cancel = Ui.Button("Cancel", isCancel: true);
        ok.Click += (_, _) =>
        {
            if (!Validate()) return;
            _ok = true;
            Close();
        };
        cancel.Click += (_, _) => Close();
        Content = Ui.Frame(body, ok, cancel);
    }

    protected virtual bool Validate() => true;

    public async Task<bool> RunAsync(Window owner)
    {
        await ShowDialog(owner);
        return _ok;
    }

    protected static TextBox NameBox(string text) => new() { Text = text, MinWidth = 160 };

    /// <summary>Port name as typed: upper case; empty means the default name.</summary>
    protected static string NameOf(TextBox box)
    {
        string s = (box.Text ?? "").Trim().ToUpperInvariant();
        return s.Length == 0 ? "-" : s;
    }
}

internal sealed class AddPairDialog : FormDialog
{
    private readonly TextBox _a = NameBox(C0C.PortNameComClass);
    private readonly TextBox _b = NameBox(C0C.PortNameComClass);

    public AddPairDialog() : base("Add port pair")
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,16,*") };
        var left = new StackPanel { Children = { Ui.Label("Port A"), _a } };
        var right = new StackPanel { Children = { Ui.Label("Port B"), _b } };
        Grid.SetColumn(right, 2);
        grid.Children.Add(left);
        grid.Children.Add(right);
        Build(new StackPanel
        {
            Children =
            {
                new TextBlock { Text = "Two ports wired to each other with a virtual null-modem cable.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12) },
                grid,
                Ui.Hint("COM# lets Windows pick a free COM number. Leave a name empty for the default (CNCA<n> / CNCB<n>)."),
            },
        }, "Add");
        Opened += (_, _) => { _a.Focus(); _a.SelectAll(); };
    }

    public string PortA => NameOf(_a);
    public string PortB => NameOf(_b);
}

internal sealed class AddLoopbackDialog : FormDialog
{
    private readonly TextBox _name = NameBox(C0C.PortNameComClass);
    private readonly NumericUpDown _count = new()
    {
        Minimum = 1, Maximum = 256, Value = 1, Increment = 1, FormatString = "0", Width = 140,
        HorizontalAlignment = HorizontalAlignment.Left,
    };
    private readonly TextBlock _error = new() { Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly CheckBox _emuBr = new() { Content = "Emulate baud rate (data comes back at the port's speed)" };

    public AddLoopbackDialog() : base("Add loopback port")
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,16,Auto") };
        var nameCol = new StackPanel { Children = { Ui.Label("Port name"), _name } };
        var countCol = new StackPanel { Children = { Ui.Label("Number of ports"), _count } };
        Grid.SetColumn(countCol, 2);
        row.Children.Add(nameCol);
        row.Children.Add(countCol);
        Build(new StackPanel
        {
            Children =
            {
                new TextBlock
                {
                    Text = "One port with a loopback plug: what you send comes back, RTS drives CTS, DTR drives DSR and DCD.",
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 12),
                },
                row,
                Ui.Hint("COM# lets Windows pick free COM numbers. Several ports from COM100 are COM100, COM101, ..."),
                _error,
                new Border { Height = 10 },
                _emuBr,
                Ui.Hint("The data is echoed by the NewVirtualSerial Loopback service; it is installed and started if needed."),
            },
        }, "Add");
        Opened += (_, _) => { _name.Focus(); _name.SelectAll(); };
    }

    public string PortName => NameOf(_name) is "-" ? C0C.PortNameComClass : NameOf(_name);
    public int Count => (int)(_count.Value ?? 1);
    public bool EmulateBaudRate => _emuBr.IsChecked == true;

    /// <summary>The names of all ports to add (COM100 x3 → COM100, COM101, COM102).</summary>
    public List<string> Names => Loopback.Names(PortName, Count);

    protected override bool Validate()
    {
        try
        {
            _ = Names;
            _error.IsVisible = false;
            return true;
        }
        catch (ArgumentException e)
        {
            _error.Text = e.Message;
            _error.IsVisible = true;
            return false;
        }
    }
}

/// <summary>Port names and the most used options of a pair (everything else: setupg or setupcn).</summary>
internal sealed class EditPairDialog : FormDialog
{
    private static readonly (string Key, string Caption)[] Options =
    [
        ("EmuBR", "Emulate baud rate"),
        ("EmuOverrun", "Enable buffer overrun"),
        ("ExclusiveMode", "Hide the port while it is open"),
        ("HiddenMode", "Hide the port from port lists"),
    ];

    private readonly PairInfo _pair;
    private readonly bool _loopback;
    private readonly TextBox[] _names = new TextBox[2];
    private readonly CheckBox[,] _options = new CheckBox[2, Options.Length];

    public EditPairDialog(PairInfo pair, bool loopback) : base(loopback ? "Loopback port" : "Port pair")
    {
        _pair = pair;
        _loopback = loopback;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(loopback ? "*" : "*,24,*") };
        for (int i = 0; i < (loopback ? 1 : 2); i++)
        {
            var port = pair[i == 0];
            _names[i] = NameBox(port.DisplayName);
            var col = new StackPanel { Spacing = 2 };
            col.Children.Add(Ui.Label(loopback ? "Port name" : $"Port {(i == 0 ? "A" : "B")}  ({port.Id})"));
            col.Children.Add(_names[i]);
            col.Children.Add(new Border { Height = 8 });
            for (int k = 0; k < Options.Length; k++)
            {
                if (loopback && Options[k].Key == "HiddenMode") continue;
                var cb = new CheckBox { Content = Options[k].Caption, IsChecked = port.Parameters.GetValue(Options[k].Key) == "yes" };
                _options[i, k] = cb;
                col.Children.Add(cb);
            }
            Grid.SetColumn(col, i * 2);
            grid.Children.Add(col);
        }
        Build(new StackPanel
        {
            Children =
            {
                grid,
                Ui.Hint(loopback
                    ? $"Pair {pair.Num}; the echo end {pair.B.Id} is hidden and opened by the loopback service."
                    : "Use the classic window (setupg) or setupcn for the pin wiring and the other parameters."),
            },
        }, "Apply");
    }

    private readonly string?[] _real = new string?[2];

    /// <summary>
    /// COM number to assign after <see cref="Changes"/> was applied: a port renamed to COM&lt;n&gt; becomes a
    /// COM# (Ports class) port first, so it is listed under "Ports (COM &amp; LPT)".
    /// </summary>
    public string? RealName(bool isA) => _real[isA ? 0 : 1];

    /// <summary>Parameter changes per side (null when nothing changed).</summary>
    public string? Changes(bool isA)
    {
        int i = isA ? 0 : 1;
        if (_names[i] == null) return null;
        var port = _pair[isA];
        var parts = new List<string>();

        string name = NameOf(_names[i]);
        if (!name.Equals(port.DisplayName, StringComparison.OrdinalIgnoreCase))
        {
            // COM# ports keep PortName=COM# and get a new real name; others are renamed directly.
            if (C0C.IsComClass(port.Parameters.PortName) && name != "-" && !C0C.IsComClass(name))
            {
                parts.Add("RealPortName=" + name);
            }
            else if (Com0comSetup.IsComNumberName(name))
            {
                parts.Add("PortName=" + C0C.PortNameComClass);
                _real[i] = name;
            }
            else
            {
                parts.Add("PortName=" + name);
            }
        }
        for (int k = 0; k < Options.Length; k++)
        {
            var cb = _options[i, k];
            if (cb == null) continue;
            bool was = port.Parameters.GetValue(Options[k].Key) == "yes";
            if (cb.IsChecked == true != was) parts.Add($"{Options[k].Key}={(cb.IsChecked == true ? "yes" : "no")}");
        }
        return parts.Count == 0 ? null : string.Join(',', parts);
    }
}

/// <summary>Output of the setup operations (what setupcn would have printed).</summary>
internal sealed class LogWindow : Window
{
    private readonly TextBox _text = new()
    {
        IsReadOnly = true,
        AcceptsReturn = true,
        TextWrapping = TextWrapping.NoWrap,
        FontFamily = new FontFamily("Cascadia Mono,Consolas,Courier New"),
        FontSize = 12,
    };

    public LogWindow(string text)
    {
        Title = "NewVirtualSerial - log";
        Icon = App.Icon;
        Width = 760;
        Height = 420;
        _text.Text = text;
        Content = _text;
        Opened += (_, _) => _text.CaretIndex = _text.Text?.Length ?? 0;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    public void Append(string text)
    {
        _text.Text += text;
        _text.CaretIndex = _text.Text?.Length ?? 0;
    }
}
