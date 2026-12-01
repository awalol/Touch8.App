using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Touch8.Windows;

internal static class T1Device
{
    internal static readonly Guid DisplayInterface = new("2003cacd-9e7c-477c-ab06-a5a8bbb1a63e");
    internal static readonly Guid HidInterface = new("4d1e55b2-f16f-11cf-88cb-001111000030");

    private const uint PresentInterfaces = 0;
    private const uint BufferSmall = 0x1a;
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint ShareReadWrite = 3;
    private const uint OpenExisting = 3;
    private const uint Overlapped = 0x40000000;

    internal static string? FindInterface(Guid interfaceClass, string hardwareId)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            uint result = CM_Get_Device_Interface_List_SizeW(out uint length, in interfaceClass, null, PresentInterfaces);
            if (result != 0)
                throw new IOException($"无法枚举设备接口 (CONFIGRET 0x{result:X})");

            var buffer = new char[length];
            result = CM_Get_Device_Interface_ListW(in interfaceClass, null, buffer, length, PresentInterfaces);
            if (result == BufferSmall)
                continue;
            if (result != 0)
                throw new IOException($"无法枚举设备接口 (CONFIGRET 0x{result:X})");

            var matches = new string(buffer).Split('\0', StringSplitOptions.RemoveEmptyEntries)
                .Where(path => path.StartsWith(hardwareId + "#", StringComparison.OrdinalIgnoreCase) ||
                    path.StartsWith(hardwareId + "&COL", StringComparison.OrdinalIgnoreCase))
                .Take(2)
                .ToArray();
            return matches.Length switch
            {
                0 => null,
                1 => matches[0],
                _ => throw new IOException("发现多个 T1 设备接口，请只连接一条 Touch Bar")
            };
        }

        throw new IOException("设备接口列表正在变化");
    }

    internal static SafeFileHandle OpenDisplay(string path) => Open(path, GenericWrite, 0, 0);

    internal static SafeFileHandle OpenTouch(string path) => Open(path, GenericRead, ShareReadWrite, Overlapped);

    private static SafeFileHandle Open(string path, uint access, uint share, uint flags)
    {
        var handle = CreateFileW(path, access, share, 0, OpenExisting, flags, 0);
        if (!handle.IsInvalid)
            return handle;

        int error = Marshal.GetLastPInvokeError();
        handle.Dispose();
        throw new Win32Exception(error);
    }

    internal static void UpdateDisplay(SafeFileHandle handle, byte[] packet, int length)
    {
        const uint updateFramebuffer = 0x8086a004;
        if (!DeviceIoControl(handle, updateFramebuffer, packet, length, 0, 0, out _, 0))
            throw new Win32Exception(Marshal.GetLastPInvokeError());
    }

    internal static void ClearDisplay(SafeFileHandle handle)
    {
        const uint clearFramebuffer = 0x8086a008;
        if (!DeviceIoControl(handle, clearFramebuffer, null, 0, 0, 0, out _, 0))
            throw new Win32Exception(Marshal.GetLastPInvokeError());
    }

    internal static void ValidateTouchReport(SafeFileHandle handle)
    {
        if (!HidD_GetPreparsedData(handle, out nint data))
            throw new Win32Exception(Marshal.GetLastPInvokeError());

        try
        {
            const int hidSuccess = 0x00110000;
            if (HidP_GetCaps(data, out var caps) != hidSuccess ||
                caps.UsagePage != 0x0d || caps.Usage != 0x05 ||
                caps.InputReportLength != T1TouchReports.ReportLength)
                throw new IOException("T1 触摸接口的 HID 报告格式不兼容");
        }
        finally
        {
            HidD_FreePreparsedData(data);
        }
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_Interface_List_SizeW(out uint length, in Guid interfaceClass,
        string? deviceInstance, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint CM_Get_Device_Interface_ListW(in Guid interfaceClass, string? deviceInstance,
        [Out] char[] buffer, uint length, uint flags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, nint security,
        uint disposition, uint flags, nint template);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, byte[]? input, int length,
        nint output, int capacity, out uint returned, nint overlapped);

    [DllImport("hid.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle handle, out nint data);

    [DllImport("hid.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_FreePreparsedData(nint data);

    [DllImport("hid.dll", ExactSpelling = true)]
    private static extern int HidP_GetCaps(nint data, out HidCaps caps);

    [StructLayout(LayoutKind.Sequential, Size = 64)]
    private struct HidCaps
    {
        internal ushort Usage;
        internal ushort UsagePage;
        internal ushort InputReportLength;
    }
}
