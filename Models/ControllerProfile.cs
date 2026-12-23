using System.Text.Json.Serialization;

namespace LkickBridge.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LeverOutputMode
{
    Off,
    RelativeMouseX,
    AbsoluteScreenX
}

public sealed class LeverSettings
{
    public LeverOutputMode Mode { get; set; } = LeverOutputMode.Off;
    public double Sensitivity { get; set; } = 1.6;
    public double DeadzonePercent { get; set; } = 0.8;
    public bool Invert { get; set; } = false;
    public double AbsoluteMinScreenPercent { get; set; } = 5.0;
    public double AbsoluteMaxScreenPercent { get; set; } = 95.0;
    public double Smoothing { get; set; } = 0.0;

    public LeverSettings Clone() => new()
    {
        Mode = Mode,
        Sensitivity = Sensitivity,
        DeadzonePercent = DeadzonePercent,
        Invert = Invert,
        AbsoluteMinScreenPercent = AbsoluteMinScreenPercent,
        AbsoluteMaxScreenPercent = AbsoluteMaxScreenPercent,
        Smoothing = Smoothing
    };
}

public sealed class ControllerProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "New Profile";
    public string Description { get; set; } = "";
    public List<string> TargetProcesses { get; set; } = [];

    /// <summary>
    /// Maps each logical controller button to a Win32 Virtual-Key code (0 = unbound).
    /// </summary>
    public Dictionary<ControllerButtonId, ushort> KeyBindings { get; set; } = new();

    public LeverSettings Lever { get; set; } = new();

    public ControllerProfile Clone(string newName)
    {
        return new ControllerProfile
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = newName,
            Description = Description,
            TargetProcesses = [.. TargetProcesses],
            KeyBindings = new Dictionary<ControllerButtonId, ushort>(KeyBindings),
            Lever = Lever.Clone()
        };
    }
}
