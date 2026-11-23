using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace Com0com.Setupgn;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args) =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .StartWithClassicDesktopLifetime(args);
}

internal sealed class App : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        // Compact list rows: the Fluent default padding (12,9,12,12) leaves a lot of empty space per row.
        Styles.Add(new Style(x => x.OfType<ListBoxItem>())
        {
            Setters = { new Setter(TemplatedControl.PaddingProperty, new Thickness(10, 3, 10, 3)) },
        });
        RequestedThemeVariant = ThemeVariant.Light;
        Name = "NewVirtualSerial";
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.MainWindow = new MainWindow();
        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>The application icon (embedded setupgn.ico).</summary>
    public static WindowIcon? Icon
    {
        get
        {
            var s = typeof(App).Assembly.GetManifestResourceStream("setupgn.ico");
            return s == null ? null : new WindowIcon(s);
        }
    }
}
