using System.Diagnostics;
using System.Runtime.InteropServices;
using LkickBridge.Models;
using LkickBridge.Native;
using Microsoft.Win32.SafeHandles;

namespace LkickBridge.Services;

public sealed class HidDeviceReader : IDisposable
{
    private readonly Func<HardwareCalibration> _getCalibration;
    private readonly ManualResetEventSlim _wakeEvent = new(false);
    private readonly object _handleLock = new();

    private Thread? _workerThread;
    private SafeFileHandle? _activeHandle;
    private volatile bool _stopRequested;
    private volatile bool _suspended;
    private string? _suspendReason;

    private DeviceConnectionStatus _status = DeviceConnectionStatus.Disconnected;
    private string _statusMessage = "Đang chờ kết nối LKICK (VID_0CA3&PID_0021)...";
    private HidDeviceInfo? _connectedDevice;

    public event Action<HardwareSnapshot>? ReportReceived;
    public event Action<DeviceConnectionStatus, string, HidDeviceInfo?>? StatusChanged;

    public DeviceConnectionStatus Status => _status;
    public string StatusMessage => _statusMessage;
    public HidDeviceInfo? ConnectedDevice => _connectedDevice;

    public HidDeviceReader(Func<HardwareCalibration> getCalibration)
    {
        _getCalibration = getCalibration;
    }

    public void Start()
    {
        if (_workerThread is not null)
        {
            return;
        }

        _stopRequested = false;
        _workerThread = new Thread(WorkerLoop)
        {
            Name = "LkickHidReaderThread",
            IsBackground = true,
            Priority = ThreadPriority.AboveNormal
        };
        _workerThread.Start();
    }

    public void SetSuspended(bool suspended, string? reason = null)
    {
        if (_suspended == suspended && _suspendReason == reason)
        {
            return;
        }

        _suspended = suspended;
        _suspendReason = reason;

        if (suspended)
        {
            CancelCurrentIo();
        }

        _wakeEvent.Set();
    }

    public void ForceReconnect()
    {
        CancelCurrentIo();
        _wakeEvent.Set();
    }

    private void CancelCurrentIo()
    {
        lock (_handleLock)
        {
            if (_activeHandle is not null && !_activeHandle.IsInvalid && !_activeHandle.IsClosed)
            {
                Win32Hid.CancelIoEx(_activeHandle, IntPtr.Zero);
            }
        }
    }

    private void UpdateStatus(DeviceConnectionStatus status, string message, HidDeviceInfo? device)
    {
        bool changed = _status != status || _statusMessage != message || _connectedDevice?.DevicePath != device?.DevicePath;
        _status = status;
        _statusMessage = message;
        _connectedDevice = device;

        if (changed)
        {
            StatusChanged?.Invoke(status, message, device);
        }
    }

    private void WorkerLoop()
    {
        using var ioEvent = new ManualResetEvent(false);
        var waitHandles = new WaitHandle[] { ioEvent, _wakeEvent.WaitHandle };

        long sequence = 0;

        while (!_stopRequested)
        {
            if (_suspended)
            {
                CloseActiveHandle();
                UpdateStatus(
                    DeviceConnectionStatus.ReleasedForProtectedGame,
                    string.IsNullOrWhiteSpace(_suspendReason)
                        ? "Đã nhả HID hoàn toàn cho O.N.G.E.K.I."
                        : _suspendReason,
                    null);

                _wakeEvent.Wait(300);
                _wakeEvent.Reset();
                continue;
            }

            var cal = _getCalibration();
            var deviceInfo = Win32Hid.FindTargetIo4Device(cal.VendorId, cal.ProductId);

            if (deviceInfo is null)
            {
                UpdateStatus(
                    DeviceConnectionStatus.Disconnected,
                    $"Chưa thấy thiết bị HID (VID_{cal.VendorId:X4}&PID_{cal.ProductId:X4}). Cắm USB để tự kết nối...",
                    null);

                _wakeEvent.Wait(700);
                _wakeEvent.Reset();
                continue;
            }

            SafeFileHandle handle = Win32Hid.OpenForRead(deviceInfo.DevicePath);
            if (handle.IsInvalid)
            {
                int err = Marshal.GetLastWin32Error();
                handle.Dispose();
                UpdateStatus(
                    DeviceConnectionStatus.Error,
                    $"Tìm thấy thiết bị nhưng không mở được HID (Win32 Error {err}). Đang thử lại...",
                    deviceInfo);

                _wakeEvent.Wait(1000);
                _wakeEvent.Reset();
                continue;
            }

            lock (_handleLock)
            {
                _activeHandle = handle;
            }

            int reportLen = Math.Max(64, deviceInfo.InputReportByteLength);
            byte[] buffer = new byte[reportLen];

            string label = string.IsNullOrWhiteSpace(deviceInfo.ProductName)
                ? $"HID VID_{deviceInfo.VendorId:X4}&PID_{deviceInfo.ProductId:X4}"
                : deviceInfo.ProductName;

            UpdateStatus(
                DeviceConnectionStatus.Connected,
                $"Đã kết nối: {label} ({reportLen}B report)",
                deviceInfo);

            var rateWatch = Stopwatch.StartNew();
            int rateCounter = 0;
            double currentHz = 0;

            try
            {
                while (!_stopRequested && !_suspended)
                {
                    ioEvent.Reset();
                    var overlapped = new NativeOverlapped
                    {
                        EventHandle = ioEvent.SafeWaitHandle.DangerousGetHandle()
                    };

                    bool ok = Win32Hid.ReadFile(handle, buffer, (uint)reportLen, out uint bytesRead, ref overlapped);
                    if (!ok)
                    {
                        int err = Marshal.GetLastWin32Error();
                        if (err == Win32Hid.ERROR_IO_PENDING)
                        {
                            int signaled = WaitHandle.WaitAny(waitHandles, 500);
                            if (signaled == 1)
                            {
                                // Wake requested (suspend / reconnect / stop)
                                Win32Hid.CancelIoEx(handle, IntPtr.Zero);
                                _wakeEvent.Reset();
                                break;
                            }
                            if (signaled == WaitHandle.WaitTimeout)
                            {
                                // Device idle without sending reports; keep waiting on same overlapped I/O
                                // Cancel cleanly and loop so we check flags
                                Win32Hid.CancelIoEx(handle, IntPtr.Zero);
                                Win32Hid.GetOverlappedResult(handle, ref overlapped, out _, true);
                                continue;
                            }

                            if (!Win32Hid.GetOverlappedResult(handle, ref overlapped, out bytesRead, false))
                            {
                                int ovErr = Marshal.GetLastWin32Error();
                                if (ovErr == Win32Hid.ERROR_OPERATION_ABORTED)
                                {
                                    break;
                                }
                                // Device unplugged or I/O error
                                break;
                            }
                        }
                        else
                        {
                            // Unplugged or broken pipe
                            break;
                        }
                    }

                    if (bytesRead == 0)
                    {
                        continue;
                    }

                    rateCounter++;
                    if (rateWatch.ElapsedMilliseconds >= 500)
                    {
                        currentHz = rateCounter * 1000.0 / rateWatch.ElapsedMilliseconds;
                        rateCounter = 0;
                        rateWatch.Restart();
                    }

                    sequence++;
                    var snapshot = ParseIo4Report(buffer, (int)bytesRead, _getCalibration(), currentHz, sequence);
                    ReportReceived?.Invoke(snapshot);
                }
            }
            catch
            {
                // Device removed mid-read; clean up and re-enter discovery loop
            }
            finally
            {
                CloseActiveHandle();
            }

            if (!_stopRequested && !_suspended)
            {
                UpdateStatus(
                    DeviceConnectionStatus.Disconnected,
                    "Thiết bị vừa ngắt kết nối. Đang chờ cắm lại...",
                    null);
                _wakeEvent.Wait(400);
                _wakeEvent.Reset();
            }
        }

        CloseActiveHandle();
    }

    private void CloseActiveHandle()
    {
        lock (_handleLock)
        {
            if (_activeHandle is not null)
            {
                try
                {
                    if (!_activeHandle.IsInvalid && !_activeHandle.IsClosed)
                    {
                        Win32Hid.CancelIoEx(_activeHandle, IntPtr.Zero);
                    }
                    _activeHandle.Dispose();
                }
                catch
                {
                }
                finally
                {
                    _activeHandle = null;
                }
            }
        }
    }

    public static HardwareSnapshot ParseIo4Report(
        byte[] buffer,
        int length,
        HardwareCalibration cal,
        double pollHz,
        long sequence)
    {
        byte[] rawCopy = new byte[length];
        Buffer.BlockCopy(buffer, 0, rawCopy, 0, length);

        // Determine payload offset:
        // Standard IO4 HID has report_id (0x01) at index 0 -> adcs start at index 1, buttons at 29..32.
        // If Windows prepends 0x00 before a 64-byte report (length == 65 && buf[0] == 0x00), shift by +1.
        int offset = cal.ReportOffsetOverride >= 0
            ? cal.ReportOffsetOverride
            : (length >= 65 && rawCopy[0] == 0x00 ? 1 : 0);

        var adcs = new ushort[8];
        for (int i = 0; i < 8; i++)
        {
            int idx = offset + 1 + (i * 2);
            if (idx + 1 < length)
            {
                adcs[i] = (ushort)(rawCopy[idx] | (rawCopy[idx + 1] << 8));
            }
        }

        ushort btn0 = 0;
        ushort btn1 = 0;
        int btnOffset = offset + 29;
        if (btnOffset + 3 < length)
        {
            btn0 = (ushort)(rawCopy[btnOffset] | (rawCopy[btnOffset + 1] << 8));
            btn1 = (ushort)(rawCopy[btnOffset + 2] | (rawCopy[btnOffset + 3] << 8));
        }

        uint rawButtons = (uint)btn0 | ((uint)btn1 << 16);
        byte sysStatus = (offset + 33 < length) ? rawCopy[offset + 33] : (byte)0;
        byte usbStatus = (offset + 34 < length) ? rawCopy[offset + 34] : (byte)0;

        int leverCh = Math.Clamp(cal.LeverAdcChannel, 0, 7);
        ushort leverRaw = adcs[leverCh];

        double min = cal.LeverMin;
        double max = cal.LeverMax;
        double leverNorm;
        if (Math.Abs(max - min) < 1.0)
        {
            leverNorm = leverRaw / 65535.0;
        }
        else
        {
            leverNorm = (leverRaw - min) / (max - min);
        }

        leverNorm = Math.Clamp(leverNorm, 0.0, 1.0);
        if (cal.LeverHardwareInvert)
        {
            leverNorm = 1.0 - leverNorm;
        }

        var pressed = new Dictionary<ControllerButtonId, bool>(ControllerButtonMetadata.All.Length);
        foreach (var btnId in ControllerButtonMetadata.All)
        {
            bool isPressed = false;
            if (cal.ButtonBits.TryGetValue(btnId, out var map) && map.BitIndex >= 0 && map.BitIndex < 32)
            {
                bool bitVal = ((rawButtons >> map.BitIndex) & 1u) != 0;
                isPressed = map.ActiveHigh ? bitVal : !bitVal;
            }
            pressed[btnId] = isPressed;
        }

        return new HardwareSnapshot
        {
            RawReport = rawCopy,
            PayloadOffset = offset,
            RawButtons = rawButtons,
            Adcs = adcs,
            SystemStatus = sysStatus,
            UsbStatus = usbStatus,
            LeverRaw = leverRaw,
            LeverNormalized = leverNorm,
            PressedButtons = pressed,
            PollRateHz = pollHz,
            Sequence = sequence
        };
    }

    public void Dispose()
    {
        _stopRequested = true;
        CancelCurrentIo();
        _wakeEvent.Set();
        _workerThread?.Join(1500);
        _wakeEvent.Dispose();
    }
}
