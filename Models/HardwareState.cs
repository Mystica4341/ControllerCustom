namespace LkickBridge.Models;

public enum DeviceConnectionStatus
{
    Disconnected,
    Connected,
    ReleasedForProtectedGame,
    Error
}

public sealed class HardwareSnapshot
{
    public byte[] RawReport { get; init; } = [];
    public int PayloadOffset { get; init; }
    public uint RawButtons { get; init; }
    public ushort[] Adcs { get; init; } = new ushort[8];
    public byte SystemStatus { get; init; }
    public byte UsbStatus { get; init; }
    public double LeverNormalized { get; init; } = 0.5;
    public ushort LeverRaw { get; init; }
    public Dictionary<ControllerButtonId, bool> PressedButtons { get; init; } = new();
    public double PollRateHz { get; init; }
    public long Sequence { get; init; }
}
