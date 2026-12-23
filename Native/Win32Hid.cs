using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace LkickBridge.Native;

public sealed class HidDeviceInfo
{
    public required string DevicePath { get; init; }
    public ushort VendorId { get; init; }
    public ushort ProductId { get; init; }
    public ushort VersionNumber { get; init; }
    public ushort UsagePage { get; init; }
    public ushort Usage { get; init; }
    public int InputReportByteLength { get; init; }
    public int OutputReportByteLength { get; init; }
    public string ProductName { get; init; } = "";
}

public static class Win32Hid
{
    private const int DIGCF_PRESENT = 0x00000002;
    private const int DIGCF_DEVICEINTERFACE = 0x00000010;

    public const uint GENERIC_READ = 0x80000000;
    public const uint GENERIC_WRITE = 0x40000000;
    public const uint FILE_SHARE_READ = 0x00000001;
    public const uint FILE_SHARE_WRITE = 0x00000002;
    public const uint OPEN_EXISTING = 3;
    public const uint FILE_FLAG_OVERLAPPED = 0x40000000;

    public const int ERROR_IO_PENDING = 997;
    public const int ERROR_OPERATION_ABORTED = 995;

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public int cbSize;
        public Guid InterfaceClassGuid;
        public int Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDD_ATTRIBUTES
    {
        public int Size;
        public ushort VendorID;
        public ushort ProductID;
        public ushort VersionNumber;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDP_CAPS
    {
        public ushort Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)]
        public ushort[] Reserved;
        public ushort NumberLinkCollectionNodes;
        public ushort NumberInputButtonCaps;
        public ushort NumberInputValueCaps;
        public ushort NumberInputDataIndices;
        public ushort NumberOutputButtonCaps;
        public ushort NumberOutputValueCaps;
        public ushort NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps;
        public ushort NumberFeatureValueCaps;
        public ushort NumberFeatureDataIndices;
    }

    [DllImport("hid.dll", SetLastError = true)]
    private static extern void HidD_GetHidGuid(out Guid hidGuid);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_GetAttributes(SafeFileHandle hidDeviceObject, ref HIDD_ATTRIBUTES attributes);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle hidDeviceObject, out IntPtr preparsedData);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

    [DllImport("hid.dll", SetLastError = true)]
    private static extern int HidP_GetCaps(IntPtr preparsedData, out HIDP_CAPS capabilities);

    [DllImport("hid.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool HidD_GetProductString(SafeFileHandle hidDeviceObject, StringBuilder buffer, int bufferLength);

    [DllImport("hid.dll", SetLastError = true)]
    public static extern bool HidD_SetNumInputBuffers(SafeFileHandle hidDeviceObject, int numberBuffers);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(
        ref Guid classGuid,
        string? enumerator,
        IntPtr hwndParent,
        int flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(
        IntPtr deviceInfoSet,
        IntPtr deviceInfoData,
        ref Guid interfaceClassGuid,
        int memberIndex,
        ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(
        IntPtr deviceInfoSet,
        ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData,
        IntPtr deviceInterfaceDetailData,
        int deviceInterfaceDetailDataSize,
        out int requiredSize,
        IntPtr deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    public static extern SafeFileHandle CreateFile(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool ReadFile(
        SafeFileHandle hFile,
        byte[] lpBuffer,
        uint nNumberOfBytesToRead,
        out uint lpNumberOfBytesRead,
        ref NativeOverlapped lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GetOverlappedResult(
        SafeFileHandle hFile,
        ref NativeOverlapped lpOverlapped,
        out uint lpNumberOfBytesTransferred,
        bool bWait);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool CancelIoEx(SafeFileHandle hFile, IntPtr lpOverlapped);

    public static List<HidDeviceInfo> EnumerateDevices(ushort? filterVid = null, ushort? filterPid = null)
    {
        var results = new List<HidDeviceInfo>();
        HidD_GetHidGuid(out var hidGuid);

        var infoSet = SetupDiGetClassDevs(ref hidGuid, null, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        if (infoSet == IntPtr.Zero || infoSet == new IntPtr(-1))
        {
            return results;
        }

        try
        {
            var interfaceData = new SP_DEVICE_INTERFACE_DATA
            {
                cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>()
            };

            for (int index = 0; SetupDiEnumDeviceInterfaces(infoSet, IntPtr.Zero, ref hidGuid, index, ref interfaceData); index++)
            {
                SetupDiGetDeviceInterfaceDetail(infoSet, ref interfaceData, IntPtr.Zero, 0, out int requiredSize, IntPtr.Zero);
                if (requiredSize <= 0)
                {
                    continue;
                }

                IntPtr detailBuffer = Marshal.AllocHGlobal(requiredSize);
                try
                {
                    int cbSize = IntPtr.Size == 8 ? 8 : 6;
                    Marshal.WriteInt32(detailBuffer, cbSize);

                    if (!SetupDiGetDeviceInterfaceDetail(infoSet, ref interfaceData, detailBuffer, requiredSize, out _, IntPtr.Zero))
                    {
                        continue;
                    }

                    string? devicePath = Marshal.PtrToStringUni(detailBuffer + 4);
                    if (string.IsNullOrWhiteSpace(devicePath))
                    {
                        continue;
                    }

                    // Fast path pre-filter on path string if VID/PID requested
                    if (filterVid.HasValue && !devicePath.Contains($"vid_{filterVid.Value:x4}", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    if (filterPid.HasValue && !devicePath.Contains($"pid_{filterPid.Value:x4}", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    // Query metadata with zero access (works even on keyboards/locked handles)
                    using var queryHandle = CreateFile(
                        devicePath,
                        0,
                        FILE_SHARE_READ | FILE_SHARE_WRITE,
                        IntPtr.Zero,
                        OPEN_EXISTING,
                        0,
                        IntPtr.Zero);

                    if (queryHandle.IsInvalid)
                    {
                        continue;
                    }

                    var attrs = new HIDD_ATTRIBUTES { Size = Marshal.SizeOf<HIDD_ATTRIBUTES>() };
                    if (!HidD_GetAttributes(queryHandle, ref attrs))
                    {
                        continue;
                    }

                    if (filterVid.HasValue && attrs.VendorID != filterVid.Value) continue;
                    if (filterPid.HasValue && attrs.ProductID != filterPid.Value) continue;

                    ushort usagePage = 0;
                    ushort usage = 0;
                    int inputLen = 0;
                    int outputLen = 0;

                    if (HidD_GetPreparsedData(queryHandle, out IntPtr preparsed) && preparsed != IntPtr.Zero)
                    {
                        try
                        {
                            if (HidP_GetCaps(preparsed, out var caps) >= 0)
                            {
                                usagePage = caps.UsagePage;
                                usage = caps.Usage;
                                inputLen = caps.InputReportByteLength;
                                outputLen = caps.OutputReportByteLength;
                            }
                        }
                        finally
                        {
                            HidD_FreePreparsedData(preparsed);
                        }
                    }

                    var productBuilder = new StringBuilder(256);
                    string productName = HidD_GetProductString(queryHandle, productBuilder, productBuilder.Capacity * 2)
                        ? productBuilder.ToString().Trim()
                        : "";

                    results.Add(new HidDeviceInfo
                    {
                        DevicePath = devicePath,
                        VendorId = attrs.VendorID,
                        ProductId = attrs.ProductID,
                        VersionNumber = attrs.VersionNumber,
                        UsagePage = usagePage,
                        Usage = usage,
                        InputReportByteLength = inputLen,
                        OutputReportByteLength = outputLen,
                        ProductName = productName
                    });
                }
                finally
                {
                    Marshal.FreeHGlobal(detailBuffer);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(infoSet);
        }

        return results;
    }

    /// <summary>
    /// Picks the best IO4 / Game Controller HID interface (skipping standard Keyboard/Mouse collections like COL02).
    /// </summary>
    public static HidDeviceInfo? FindTargetIo4Device(ushort vid, ushort pid)
    {
        var candidates = EnumerateDevices(vid, pid);
        if (candidates.Count == 0)
        {
            return null;
        }

        // Filter out standard Keyboard (UsagePage=1, Usage=6) and Mouse (UsagePage=1, Usage=2)
        var nonKbMouse = candidates
            .Where(d => !(d.UsagePage == 0x01 && (d.Usage == 0x06 || d.Usage == 0x02)))
            .ToList();

        var pool = nonKbMouse.Count > 0 ? nonKbMouse : candidates;

        // Prefer Gamepad/Joystick (UsagePage=1, Usage=4 or 5) or Vendor-defined with >= 32-byte input report
        return pool
            .OrderByDescending(d => d.InputReportByteLength >= 64)
            .ThenByDescending(d => d.UsagePage == 0x01 && (d.Usage == 0x04 || d.Usage == 0x05))
            .ThenByDescending(d => d.InputReportByteLength)
            .FirstOrDefault();
    }

    public static SafeFileHandle OpenForRead(string devicePath)
    {
        var handle = CreateFile(
            devicePath,
            GENERIC_READ | GENERIC_WRITE,
            FILE_SHARE_READ | FILE_SHARE_WRITE,
            IntPtr.Zero,
            OPEN_EXISTING,
            FILE_FLAG_OVERLAPPED,
            IntPtr.Zero);

        if (handle.IsInvalid)
        {
            handle.Dispose();
            handle = CreateFile(
                devicePath,
                GENERIC_READ,
                FILE_SHARE_READ | FILE_SHARE_WRITE,
                IntPtr.Zero,
                OPEN_EXISTING,
                FILE_FLAG_OVERLAPPED,
                IntPtr.Zero);
        }

        if (!handle.IsInvalid)
        {
            // Keep input ring buffer small/fresh for minimal latency
            HidD_SetNumInputBuffers(handle, 8);
        }

        return handle;
    }
}
