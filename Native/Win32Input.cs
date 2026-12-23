using System.Runtime.InteropServices;

namespace LkickBridge.Native;

public static class Win32Input
{
    private const uint INPUT_MOUSE = 0;
    private const uint INPUT_KEYBOARD = 1;

    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint KEYEVENTF_SCANCODE = 0x0008;

    private const uint MOUSEEVENTF_MOVE = 0x0001;
    private const uint MOUSEEVENTF_ABSOLUTE = 0x8000;
    private const uint MOUSEEVENTF_VIRTUALDESK = 0x4000;

    private const uint MAPVK_VK_TO_VSC_EX = 4;

    private const int SM_XVIRTUALSCREEN = 76;
    private const int SM_YVIRTUALSCREEN = 77;
    private const int SM_CXVIRTUALSCREEN = 78;
    private const int SM_CYVIRTUALSCREEN = 79;
    private const int SM_CXSCREEN = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint uCode, uint uMapType);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    private static readonly HashSet<ushort> ExtendedVirtualKeys =
    [
        0x21, 0x22, 0x23, 0x24, // PgUp, PgDn, End, Home
        0x25, 0x26, 0x27, 0x28, // Arrows
        0x2D, 0x2E,             // Insert, Delete
        0x5B, 0x5C, 0x5D,       // LWin, RWin, Apps
        0x6F,                   // Numpad Divide
        0x90,                   // NumLock
        0xA3, 0xA5              // RControl, RAlt
    ];

    public static void SendKey(ushort virtualKey, bool isDown)
    {
        if (virtualKey == 0)
        {
            return;
        }

        uint scanEx = MapVirtualKey(virtualKey, MAPVK_VK_TO_VSC_EX);
        ushort scanCode = (ushort)(scanEx & 0xFF);
        bool isExtended = ((scanEx & 0xFF00) == 0xE000) || ExtendedVirtualKeys.Contains(virtualKey);

        uint flags = KEYEVENTF_SCANCODE;
        if (isExtended)
        {
            flags |= KEYEVENTF_EXTENDEDKEY;
        }
        if (!isDown)
        {
            flags |= KEYEVENTF_KEYUP;
        }

        // Fallback if virtual key has no scan code
        ushort wVk = 0;
        if (scanCode == 0)
        {
            flags &= ~KEYEVENTF_SCANCODE;
            wVk = virtualKey;
        }

        var inputs = new INPUT[1];
        inputs[0].type = INPUT_KEYBOARD;
        inputs[0].U.ki = new KEYBDINPUT
        {
            wVk = wVk,
            wScan = scanCode,
            dwFlags = flags,
            time = 0,
            dwExtraInfo = IntPtr.Zero
        };

        SendInput(1, inputs, Marshal.SizeOf<INPUT>());
    }

    public static void SendMouseRelativeX(int dx)
    {
        if (dx == 0)
        {
            return;
        }

        var inputs = new INPUT[1];
        inputs[0].type = INPUT_MOUSE;
        inputs[0].U.mi = new MOUSEINPUT
        {
            dx = dx,
            dy = 0,
            mouseData = 0,
            dwFlags = MOUSEEVENTF_MOVE,
            time = 0,
            dwExtraInfo = IntPtr.Zero
        };

        SendInput(1, inputs, Marshal.SizeOf<INPUT>());
    }

    /// <summary>
    /// Moves cursor horizontally to targetXPercent (0..100) of primary screen while preserving current Y.
    /// </summary>
    public static void SendMouseAbsolutePrimaryX(double targetXPercent)
    {
        targetXPercent = Math.Clamp(targetXPercent, 0.0, 100.0);

        int primaryWidth = Math.Max(1, GetSystemMetrics(SM_CXSCREEN));
        int virtLeft = GetSystemMetrics(SM_XVIRTUALSCREEN);
        int virtTop = GetSystemMetrics(SM_YVIRTUALSCREEN);
        int virtWidth = Math.Max(1, GetSystemMetrics(SM_CXVIRTUALSCREEN));
        int virtHeight = Math.Max(1, GetSystemMetrics(SM_CYVIRTUALSCREEN));

        GetCursorPos(out var currentPos);

        double pixelX = (targetXPercent / 100.0) * (primaryWidth - 1);
        int absX = (int)Math.Round(((pixelX - virtLeft) / Math.Max(1, virtWidth - 1)) * 65535.0);
        int absY = (int)Math.Round(((currentPos.Y - virtTop) / (double)Math.Max(1, virtHeight - 1)) * 65535.0);

        absX = Math.Clamp(absX, 0, 65535);
        absY = Math.Clamp(absY, 0, 65535);

        var inputs = new INPUT[1];
        inputs[0].type = INPUT_MOUSE;
        inputs[0].U.mi = new MOUSEINPUT
        {
            dx = absX,
            dy = absY,
            mouseData = 0,
            dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK,
            time = 0,
            dwExtraInfo = IntPtr.Zero
        };

        SendInput(1, inputs, Marshal.SizeOf<INPUT>());
    }

    public static string GetKeyDisplayName(ushort vk) => vk switch
    {
        0 => "(Chưa gán)",
        0x08 => "Backspace",
        0x09 => "Tab",
        0x0D => "Enter",
        0x10 => "Shift",
        0x11 => "Ctrl",
        0x12 => "Alt",
        0x1B => "Esc",
        0x20 => "Space",
        0x21 => "PgUp",
        0x22 => "PgDn",
        0x23 => "End",
        0x24 => "Home",
        0x25 => "Left",
        0x26 => "Up",
        0x27 => "Right",
        0x28 => "Down",
        0x2D => "Ins",
        0x2E => "Del",
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        >= 0x60 and <= 0x69 => $"Num {vk - 0x60}",
        0x6A => "Num *",
        0x6B => "Num +",
        0x6D => "Num -",
        0x6E => "Num .",
        0x6F => "Num /",
        >= 0x70 and <= 0x7B => $"F{vk - 0x6F}",
        0xA0 => "L-Shift",
        0xA1 => "R-Shift",
        0xA2 => "L-Ctrl",
        0xA3 => "R-Ctrl",
        0xA4 => "L-Alt",
        0xA5 => "R-Alt",
        0xBA => ";",
        0xBB => "=",
        0xBC => ",",
        0xBD => "-",
        0xBE => ".",
        0xBF => "/",
        0xC0 => "`",
        0xDB => "[",
        0xDC => "\\",
        0xDD => "]",
        0xDE => "'",
        _ => $"VK 0x{vk:X2}"
    };
}
