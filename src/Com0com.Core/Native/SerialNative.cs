using System.Runtime.InteropServices;

namespace Com0com.Core.Native;

[StructLayout(LayoutKind.Sequential)]
internal struct DEVPROPKEY
{
    public Guid fmtid;
    public uint pid;

    public DEVPROPKEY(Guid fmtid, uint pid)
    {
        this.fmtid = fmtid;
        this.pid = pid;
    }
}

/// <summary>DIF_REMOVE parameters (as devcon's RemoveCallback sets them).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct SP_REMOVEDEVICE_PARAMS
{
    public SP_CLASSINSTALL_HEADER ClassInstallHeader;
    public uint Scope;
    public uint HwProfile;
}

/// <summary>SetupAPI functions for scanning and removing serial port devices of any driver.</summary>
internal static class SerialNative
{
    /// <summary>Device setup classes of devices that get COM port names.</summary>
    public static readonly Guid GUID_DEVCLASS_PORTS = new("4D36E978-E325-11CE-BFC1-08002BE10318");
    public static readonly Guid GUID_DEVCLASS_MODEM = new("4D36E96D-E325-11CE-BFC1-08002BE10318");
    public static readonly Guid GUID_DEVCLASS_MULTIPORTSERIAL = new("50906CB8-BA12-11D1-BF5D-0000F805F530");

    public static readonly DEVPROPKEY DEVPKEY_Device_LastArrivalDate = new(new Guid("83DA6326-97A6-4088-9453-A1923F573B29"), 102);
    public static readonly DEVPROPKEY DEVPKEY_Device_LastRemovalDate = new(new Guid("83DA6326-97A6-4088-9453-A1923F573B29"), 103);

    public const uint DEVPROP_TYPE_FILETIME = 0x10;
    public const uint SPDRP_CLASS = 0x07;
    public const uint CR_NO_SUCH_DEVINST = 0x0D;
    public const uint DI_REMOVEDEVICE_GLOBAL = 0x01;

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern IntPtr SetupDiGetClassDevsW(ref Guid classGuid, string? enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    public static extern IntPtr SetupDiCreateDeviceInfoList(IntPtr classGuid, IntPtr hwndParent);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetupDiSetClassInstallParamsW(IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData,
        ref SP_REMOVEDEVICE_PARAMS classInstallParams, uint classInstallParamsSize);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetupDiOpenDeviceInfoW(IntPtr deviceInfoSet, string deviceInstanceId, IntPtr hwndParent,
        uint openFlags, ref SP_DEVINFO_DATA deviceInfoData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetupDiGetDeviceInstanceIdW(IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData,
        char[]? deviceInstanceId, uint deviceInstanceIdSize, out uint requiredSize);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetupDiGetDevicePropertyW(IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData,
        ref DEVPROPKEY propertyKey, out uint propertyType, byte[]? propertyBuffer, uint propertyBufferSize,
        out uint requiredSize, uint flags);
}
