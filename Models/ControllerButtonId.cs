namespace LkickBridge.Models;

public enum ControllerButtonId
{
    LeftSide,
    Left1,
    Left2,
    Left3,
    Right1,
    Right2,
    Right3,
    RightSide,
    LeftMenu,
    RightMenu,
    Test,
    Service
}

public static class ControllerButtonMetadata
{
    public static readonly ControllerButtonId[] All =
    [
        ControllerButtonId.LeftSide,
        ControllerButtonId.Left1,
        ControllerButtonId.Left2,
        ControllerButtonId.Left3,
        ControllerButtonId.Right1,
        ControllerButtonId.Right2,
        ControllerButtonId.Right3,
        ControllerButtonId.RightSide,
        ControllerButtonId.LeftMenu,
        ControllerButtonId.RightMenu,
        ControllerButtonId.Test,
        ControllerButtonId.Service
    ];

    public static string DisplayName(ControllerButtonId id) => id switch
    {
        ControllerButtonId.LeftSide => "L-Side (WAD Trái)",
        ControllerButtonId.Left1 => "L1 (Đỏ Trái)",
        ControllerButtonId.Left2 => "L2 (Lục Trái)",
        ControllerButtonId.Left3 => "L3 (Lam Trái)",
        ControllerButtonId.Right1 => "R1 (Đỏ Phải)",
        ControllerButtonId.Right2 => "R2 (Lục Phải)",
        ControllerButtonId.Right3 => "R3 (Lam Phải)",
        ControllerButtonId.RightSide => "R-Side (WAD Phải)",
        ControllerButtonId.LeftMenu => "L-Menu",
        ControllerButtonId.RightMenu => "R-Menu",
        ControllerButtonId.Test => "Test",
        ControllerButtonId.Service => "Service",
        _ => id.ToString()
    };

    public static string ShortLabel(ControllerButtonId id) => id switch
    {
        ControllerButtonId.LeftSide => "L-SIDE",
        ControllerButtonId.Left1 => "L1",
        ControllerButtonId.Left2 => "L2",
        ControllerButtonId.Left3 => "L3",
        ControllerButtonId.Right1 => "R1",
        ControllerButtonId.Right2 => "R2",
        ControllerButtonId.Right3 => "R3",
        ControllerButtonId.RightSide => "R-SIDE",
        ControllerButtonId.LeftMenu => "L-MENU",
        ControllerButtonId.RightMenu => "R-MENU",
        ControllerButtonId.Test => "TEST",
        ControllerButtonId.Service => "SVC",
        _ => id.ToString()
    };
}
