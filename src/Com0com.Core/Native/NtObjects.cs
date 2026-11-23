using System.Runtime.InteropServices;

namespace Com0com.Core.Native;

/// <summary>Lists the names in an object manager directory (e.g. \Device) without opening any of the objects.</summary>
internal static unsafe class NtObjects
{
    [StructLayout(LayoutKind.Sequential)]
    private struct UNICODE_STRING
    {
        public ushort Length, MaximumLength;
        public char* Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct OBJECT_ATTRIBUTES
    {
        public int Length;
        public IntPtr RootDirectory;
        public UNICODE_STRING* ObjectName;
        public uint Attributes;
        public IntPtr SecurityDescriptor, SecurityQualityOfService;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct OBJECT_DIRECTORY_INFORMATION
    {
        public UNICODE_STRING Name, TypeName;
    }

    private const uint DIRECTORY_QUERY = 0x0001;
    private const uint OBJ_CASE_INSENSITIVE = 0x40;
    private const int STATUS_MORE_ENTRIES = 0x105;

    [DllImport("ntdll.dll")]
    private static extern int NtOpenDirectoryObject(out IntPtr handle, uint access, OBJECT_ATTRIBUTES* attributes);

    [DllImport("ntdll.dll")]
    private static extern int NtQueryDirectoryObject(IntPtr handle, void* buffer, uint length, byte returnSingleEntry,
        byte restartScan, uint* context, uint* returnLength);

    [DllImport("ntdll.dll")]
    private static extern int NtClose(IntPtr handle);

    /// <summary>Names of the objects in <paramref name="directory"/>; empty if it can't be read.</summary>
    public static List<string> Names(string directory)
    {
        var result = new List<string>();
        fixed (char* path = directory)
        {
            var name = new UNICODE_STRING
            {
                Length = (ushort)(directory.Length * 2),
                MaximumLength = (ushort)(directory.Length * 2),
                Buffer = path,
            };
            var attributes = new OBJECT_ATTRIBUTES
            {
                Length = sizeof(OBJECT_ATTRIBUTES),
                ObjectName = &name,
                Attributes = OBJ_CASE_INSENSITIVE,
            };
            if (NtOpenDirectoryObject(out IntPtr handle, DIRECTORY_QUERY, &attributes) < 0) return result;
            try
            {
                var buffer = new byte[64 * 1024];
                uint context = 0, returned = 0;
                fixed (byte* b = buffer)
                {
                    for (bool restart = true; ; restart = false)
                    {
                        int status = NtQueryDirectoryObject(handle, b, (uint)buffer.Length, 0, restart ? (byte)1 : (byte)0,
                            &context, &returned);
                        if (status < 0) break; // includes STATUS_NO_MORE_ENTRIES
                        for (var e = (OBJECT_DIRECTORY_INFORMATION*)b; e->Name.Buffer != null; e++)
                            result.Add(new string(e->Name.Buffer, 0, e->Name.Length / 2));
                        if (status != STATUS_MORE_ENTRIES) break;
                    }
                }
            }
            finally
            {
                NtClose(handle);
            }
        }
        return result;
    }
}
