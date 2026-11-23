using Com0com.Core;
using Microsoft.Win32;

namespace Com0com.Cli;

/// <summary>
/// "setupcn uninstall-package [--dry-run]": run by the NewVirtualCOMPair uninstaller. Removes only what this
/// package installed: the loopback service and the loopback ports always; the com0com driver and all port pairs
/// only if the driver was installed by this package and no original com0com installation uses it.
/// </summary>
internal static partial class Program
{
    /// <summary>Written by the installer on the first installation: 1 if the com0com driver was already there.</summary>
    private const string DriverPreinstalledValue = "DriverPreinstalled";

    private static bool PackageUninstall(Args a, Com0comSetup setup, ConsoleUi ui)
    {
        bool dryRun = a.Flag("--dry-run");
        a.End();

        bool preinstalled = DriverWasPreinstalled();
        string? original = OriginalCom0comDir();
        bool removeDriver = !preinstalled && original == null;
        ui.Print($"Driver installed before this package: {(preinstalled ? "yes" : "no")}");
        ui.Print($"Original com0com installation: {original ?? "none"}");
        ui.Print(removeDriver
            ? "Removing the loopback service, all port pairs and the com0com driver."
            : "Keeping the com0com driver and the port pairs; removing the loopback service and the loopback ports.");
        if (dryRun) return true;

        if (removeDriver) return UninstallAll(setup, ui);

        var loops = Loopback.Registered();
        if (LoopbackService.Uninstall()) ui.Print("Removed the loopback service.");
        bool ok = loops.Count == 0 || RemovePairs(setup, ui, loops);
        Loopback.UnregisterAll();
        return ok;
    }

    private static bool DriverWasPreinstalled()
    {
        using var key = Product.OpenForReading();
        return key?.GetValue(DriverPreinstalledValue) is int v && v != 0;
    }

    /// <summary>
    /// Folder of an original com0com installation (NSIS package by Vyacheslav Frolov) that still has its setupc.exe,
    /// or null. Both registry views are checked: a 32-bit installer writes to WOW6432Node.
    /// </summary>
    internal static string? OriginalCom0comDir()
    {
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var key = hklm.OpenSubKey(@"SOFTWARE\com0com");
                if (key?.GetValue("Install_Dir") is string dir && File.Exists(Path.Combine(dir, "setupc.exe")))
                    return dir;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
            }
        }
        return null;
    }
}
