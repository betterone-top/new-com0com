using Microsoft.Win32;

namespace Com0com.Core;

/// <summary>
/// Product name, and the move from the earlier name: the product was called NewVirtualCOMPair, and
/// installations of that version keep their data under that name (HKLM\SOFTWARE\NewVirtualCOMPair, the
/// NewVirtualCOMPairLoopback service). The new tools copy the registry data over the first time they need it;
/// the old key stays until the loopback service is installed under the new name (an old service may still read it).
/// </summary>
public static class Product
{
    public const string Name = "NewVirtualSerial";
    public const string LegacyName = "NewVirtualCOMPair";

    /// <summary>HKLM key of the product (the installer removes it on uninstall).</summary>
    public const string RegistryPath = @"SOFTWARE\" + Name;

    public const string LegacyRegistryPath = @"SOFTWARE\" + LegacyName;

    /// <summary>%ProgramData%\NewVirtualSerial (the loopback service log).</summary>
    public static string DataDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), Name);

    private static bool _migrated;

    /// <summary>
    /// Copies what HKLM\SOFTWARE\NewVirtualSerial is missing from HKLM\SOFTWARE\NewVirtualCOMPair (values and
    /// subkeys; existing values are not overwritten), once per process while the old key exists. The new key may
    /// already exist but be empty: the installer creates it. Needs admin rights; returns false if it couldn't
    /// (then readers use the old key, see <see cref="OpenForReading"/>).
    /// </summary>
    public static bool MigrateRegistry()
    {
        if (_migrated) return true;
        try
        {
            using var legacy = Registry.LocalMachine.OpenSubKey(LegacyRegistryPath);
            if (legacy != null)
            {
                using var target = Registry.LocalMachine.CreateSubKey(RegistryPath, true);
                CopyMissing(legacy, target);
            }
            return _migrated = true;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return false;
        }
    }

    private static void CopyMissing(RegistryKey from, RegistryKey to)
    {
        var have = to.GetValueNames().ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var name in from.GetValueNames())
            if (!have.Contains(name))
                to.SetValue(name, from.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames)!, from.GetValueKind(name));
        foreach (var sub in from.GetSubKeyNames())
        {
            using var src = from.OpenSubKey(sub);
            using var dst = to.CreateSubKey(sub, true);
            if (src != null) CopyMissing(src, dst);
        }
    }

    /// <summary>
    /// Opens <c>HKLM\SOFTWARE\NewVirtualSerial\&lt;subKey&gt;</c> for reading, migrating first. If the migration
    /// couldn't run (no admin rights) the old key is read while it exists: changes are written to both keys as long
    /// as the old one exists, so it is complete. Null if neither exists.
    /// </summary>
    public static RegistryKey? OpenForReading(string? subKey = null)
    {
        string Path(string root) => subKey == null ? root : root + @"\" + subKey;
        if (!MigrateRegistry() && Registry.LocalMachine.OpenSubKey(Path(LegacyRegistryPath)) is { } legacy) return legacy;
        return Registry.LocalMachine.OpenSubKey(Path(RegistryPath));
    }

    /// <summary>Deletes the old key once the data is under the new name (called when the old service is gone).</summary>
    public static void DeleteLegacyRegistry()
    {
        if (!MigrateRegistry()) return;
        try
        {
            Registry.LocalMachine.DeleteSubKeyTree(LegacyRegistryPath, false);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
        }
    }
}
