using System.Text.Json.Serialization;

namespace LkickBridge.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BridgeOperationMode
{
    Auto,
    ForceOn,
    Paused
}

public sealed class ButtonBitMapping
{
    /// <summary>
    /// Bit index 0..31 in combined uint32 (buttons[0] | (buttons[1] &lt;&lt; 16)).
    /// -1 means unmapped.
    /// </summary>
    public int BitIndex { get; set; } = -1;

    /// <summary>
    /// True if bit == 1 means pressed; false if bit == 0 means pressed (active-low).
    /// </summary>
    public bool ActiveHigh { get; set; } = true;
}

public sealed class HardwareCalibration
{
    public ushort VendorId { get; set; } = 0x0CA3;
    public ushort ProductId { get; set; } = 0x0021;

    /// <summary>
    /// Which of the 8 IO4 ADC channels (0..7) corresponds to the analog lever.
    /// </summary>
    public int LeverAdcChannel { get; set; } = 0;

    public ushort LeverMin { get; set; } = 0x1000;
    public ushort LeverMax { get; set; } = 0xF000;
    public bool LeverHardwareInvert { get; set; } = true;

    /// <summary>
    /// Optional extra byte offset if a firmware omits report_id and Windows prepends 0x00.
    /// -1 = Auto-detect (uses 1 when reportLen==65 &amp;&amp; byte[0]==0, else 0).
    /// </summary>
    public int ReportOffsetOverride { get; set; } = -1;

    public Dictionary<ControllerButtonId, ButtonBitMapping> ButtonBits { get; set; } = new();
}

public sealed class AppConfig
{
    public int SchemaVersion { get; set; } = 2;
    public BridgeOperationMode OperationMode { get; set; } = BridgeOperationMode.Auto;
    public string ActiveProfileId { get; set; } = "";
    public bool MinimizeToTrayOnClose { get; set; } = true;

    /// <summary>
    /// Process names (without .exe) that require full exclusive HID release (e.g. O.N.G.E.K.I.).
    /// </summary>
    public List<string> ProtectedProcesses { get; set; } =
    [
        "mu3",
        "amdaemon",
        "ongeki"
    ];

    public HardwareCalibration Hardware { get; set; } = new();
    public List<ControllerProfile> Profiles { get; set; } = [];
}
