using System.IO;
using System.Text.Json;
using LkickBridge.Models;

namespace LkickBridge.Services;

public sealed class ConfigService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public string ConfigPath { get; }

    public ConfigService()
    {
        string portablePath = Path.Combine(AppContext.BaseDirectory, "config.json");
        if (CanWriteToDirectory(AppContext.BaseDirectory))
        {
            ConfigPath = portablePath;
        }
        else
        {
            string appDataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "LkickBridge");
            Directory.CreateDirectory(appDataDir);
            ConfigPath = Path.Combine(appDataDir, "config.json");
        }
    }

    public AppConfig LoadOrCreateDefault()
    {
        if (File.Exists(ConfigPath))
        {
            try
            {
                string json = File.ReadAllText(ConfigPath);
                var loaded = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
                if (loaded is not null)
                {
                    bool migrated = EnsureDefaultsPopulated(loaded);
                    if (migrated)
                    {
                        Save(loaded);
                    }
                    return loaded;
                }
            }
            catch
            {
                // Fall back to fresh default config if file is corrupted
            }
        }

        var config = CreateDefaultConfig();
        Save(config);
        return config;
    }

    public void Save(AppConfig config)
    {
        try
        {
            string? dir = Path.GetDirectoryName(ConfigPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string json = JsonSerializer.Serialize(config, JsonOptions);
            File.WriteAllText(ConfigPath, json);
        }
        catch
        {
            // Swallow transient file lock errors during rapid edits
        }
    }

    public static AppConfig CreateDefaultConfig()
    {
        var profiles = CreateDefaultProfiles();
        return new AppConfig
        {
            SchemaVersion = 2,
            OperationMode = BridgeOperationMode.Auto,
            ActiveProfileId = profiles[0].Id,
            MinimizeToTrayOnClose = true,
            ProtectedProcesses = ["mu3", "amdaemon", "ongeki"],
            Hardware = CreateDefaultHardwareCalibration(),
            Profiles = profiles
        };
    }

    public static HardwareCalibration CreateDefaultHardwareCalibration()
    {
        // Verified LKICK H/W 5.3-D-DEV (SEGA IO4) bit positions:
        // buttons[0] = bits 0..15, buttons[1] = bits 16..31
        // Side WAD buttons (Bit 31 & Bit 14) are Active-Low (normally closed).
        return new HardwareCalibration
        {
            VendorId = 0x0CA3,
            ProductId = 0x0021,
            LeverAdcChannel = 0,
            LeverMin = 0x1000,
            LeverMax = 0xF000,
            LeverHardwareInvert = true,
            ReportOffsetOverride = -1,
            ButtonBits = new Dictionary<ControllerButtonId, ButtonBitMapping>
            {
                [ControllerButtonId.Left1] = new() { BitIndex = 0, ActiveHigh = true },
                [ControllerButtonId.Left2] = new() { BitIndex = 5, ActiveHigh = true },
                [ControllerButtonId.Left3] = new() { BitIndex = 4, ActiveHigh = true },
                [ControllerButtonId.Right1] = new() { BitIndex = 1, ActiveHigh = true },
                [ControllerButtonId.Right2] = new() { BitIndex = 16, ActiveHigh = true },
                [ControllerButtonId.Right3] = new() { BitIndex = 15, ActiveHigh = true },
                [ControllerButtonId.LeftSide] = new() { BitIndex = 31, ActiveHigh = false },
                [ControllerButtonId.RightSide] = new() { BitIndex = 14, ActiveHigh = false },
                [ControllerButtonId.LeftMenu] = new() { BitIndex = 13, ActiveHigh = true },
                [ControllerButtonId.RightMenu] = new() { BitIndex = 29, ActiveHigh = true },
                [ControllerButtonId.Test] = new() { BitIndex = 6, ActiveHigh = true },
                [ControllerButtonId.Service] = new() { BitIndex = 22, ActiveHigh = true }
            }
        };
    }

    public static List<ControllerProfile> CreateDefaultProfiles()
    {
        // Win32 Virtual-Key codes
        const ushort VK_A = 0x41, VK_C = 0x43, VK_D = 0x44, VK_F = 0x46, VK_G = 0x47;
        const ushort VK_H = 0x48, VK_J = 0x4A, VK_K = 0x4B, VK_L = 0x4C, VK_M = 0x4D, VK_S = 0x53;
        const ushort VK_SEMICOLON = 0xBA;
        const ushort VK_LSHIFT = 0xA0, VK_RSHIFT = 0xA1;
        const ushort VK_SPACE = 0x20, VK_ESC = 0x1B, VK_ENTER = 0x0D;

        return
        [
            new ControllerProfile
            {
                Id = "preset-6k-mania",
                Name = "6K Mania / DJMAX 6B",
                Description = "6 nút chính -> S D F / J K L, 2 nút hông -> L-Shift / R-Shift, tắt cần gạt",
                TargetProcesses = ["osu!", "DJMAX Respect V", "Quaver", "Etterna"],
                KeyBindings = new Dictionary<ControllerButtonId, ushort>
                {
                    [ControllerButtonId.LeftSide] = VK_LSHIFT,
                    [ControllerButtonId.Left1] = VK_S,
                    [ControllerButtonId.Left2] = VK_D,
                    [ControllerButtonId.Left3] = VK_F,
                    [ControllerButtonId.Right1] = VK_J,
                    [ControllerButtonId.Right2] = VK_K,
                    [ControllerButtonId.Right3] = VK_L,
                    [ControllerButtonId.RightSide] = VK_RSHIFT,
                    [ControllerButtonId.LeftMenu] = VK_ESC,
                    [ControllerButtonId.RightMenu] = VK_ENTER
                },
                Lever = new LeverSettings { Mode = LeverOutputMode.Off }
            },
            new ControllerProfile
            {
                Id = "preset-8k-mania",
                Name = "8K Mania / DJMAX 8B",
                Description = "2 nút hông + 6 nút chính -> A S D F / J K L ;, tắt cần gạt",
                TargetProcesses = ["DJMAX Respect V", "osu!"],
                KeyBindings = new Dictionary<ControllerButtonId, ushort>
                {
                    [ControllerButtonId.LeftSide] = VK_A,
                    [ControllerButtonId.Left1] = VK_S,
                    [ControllerButtonId.Left2] = VK_D,
                    [ControllerButtonId.Left3] = VK_F,
                    [ControllerButtonId.Right1] = VK_J,
                    [ControllerButtonId.Right2] = VK_K,
                    [ControllerButtonId.Right3] = VK_L,
                    [ControllerButtonId.RightSide] = VK_SEMICOLON,
                    [ControllerButtonId.LeftMenu] = VK_ESC,
                    [ControllerButtonId.RightMenu] = VK_ENTER
                },
                Lever = new LeverSettings { Mode = LeverOutputMode.Off }
            },
            new ControllerProfile
            {
                Id = "preset-4k-lever",
                Name = "4K + Lever (SDVX / Slider)",
                Description = "4 nút giữa (L2 L3 R1 R2 -> D F J K), L1/R3 làm FX (C/M), cần gạt -> Chuột X",
                TargetProcesses = ["usc-game", "unnamed_sdvx_clone", "osu!"],
                KeyBindings = new Dictionary<ControllerButtonId, ushort>
                {
                    [ControllerButtonId.LeftSide] = VK_LSHIFT,
                    [ControllerButtonId.Left1] = VK_C,
                    [ControllerButtonId.Left2] = VK_D,
                    [ControllerButtonId.Left3] = VK_F,
                    [ControllerButtonId.Right1] = VK_J,
                    [ControllerButtonId.Right2] = VK_K,
                    [ControllerButtonId.Right3] = VK_M,
                    [ControllerButtonId.RightSide] = VK_RSHIFT,
                    [ControllerButtonId.LeftMenu] = VK_ESC,
                    [ControllerButtonId.RightMenu] = VK_ENTER
                },
                Lever = new LeverSettings
                {
                    Mode = LeverOutputMode.RelativeMouseX,
                    Sensitivity = 1.8,
                    DeadzonePercent = 0.6,
                    Invert = false
                }
            },
            new ControllerProfile
            {
                Id = "preset-6k-lever",
                Name = "Lever Mouse + 6 Keys",
                Description = "6 nút chính -> D F G / H J K, 2 nút hông -> Shift, cần gạt -> Chuột X",
                TargetProcesses = ["vividstasis", "osu!"],
                KeyBindings = new Dictionary<ControllerButtonId, ushort>
                {
                    [ControllerButtonId.LeftSide] = VK_LSHIFT,
                    [ControllerButtonId.Left1] = VK_D,
                    [ControllerButtonId.Left2] = VK_F,
                    [ControllerButtonId.Left3] = VK_G,
                    [ControllerButtonId.Right1] = VK_H,
                    [ControllerButtonId.Right2] = VK_J,
                    [ControllerButtonId.Right3] = VK_K,
                    [ControllerButtonId.RightSide] = VK_RSHIFT,
                    [ControllerButtonId.LeftMenu] = VK_ESC,
                    [ControllerButtonId.RightMenu] = VK_ENTER
                },
                Lever = new LeverSettings
                {
                    Mode = LeverOutputMode.RelativeMouseX,
                    Sensitivity = 1.6,
                    DeadzonePercent = 0.8,
                    Invert = false
                }
            },
            new ControllerProfile
            {
                Id = "preset-muse-dash",
                Name = "Muse Dash",
                Description = "3 nút trái -> S D F (Trên), 3 nút phải -> J K L (Dưới), 2 nút hông -> Space (Fever)",
                TargetProcesses = ["MuseDash"],
                KeyBindings = new Dictionary<ControllerButtonId, ushort>
                {
                    [ControllerButtonId.LeftSide] = VK_SPACE,
                    [ControllerButtonId.Left1] = VK_S,
                    [ControllerButtonId.Left2] = VK_D,
                    [ControllerButtonId.Left3] = VK_F,
                    [ControllerButtonId.Right1] = VK_J,
                    [ControllerButtonId.Right2] = VK_K,
                    [ControllerButtonId.Right3] = VK_L,
                    [ControllerButtonId.RightSide] = VK_SPACE,
                    [ControllerButtonId.LeftMenu] = VK_ESC,
                    [ControllerButtonId.RightMenu] = VK_ENTER
                },
                Lever = new LeverSettings { Mode = LeverOutputMode.Off }
            }
        ];
    }

    private static bool EnsureDefaultsPopulated(AppConfig config)
    {
        bool changed = false;

        if (config.SchemaVersion < 2)
        {
            var freshHw = CreateDefaultHardwareCalibration();
            config.Hardware.ButtonBits = freshHw.ButtonBits;
            config.Hardware.LeverHardwareInvert = freshHw.LeverHardwareInvert;
            config.SchemaVersion = 2;
            changed = true;
        }

        if (config.Profiles.Count == 0)
        {
            config.Profiles = CreateDefaultProfiles();
            changed = true;
        }

        if (string.IsNullOrEmpty(config.ActiveProfileId) ||
            !config.Profiles.Any(p => p.Id == config.ActiveProfileId))
        {
            config.ActiveProfileId = config.Profiles[0].Id;
            changed = true;
        }

        if (config.Hardware.ButtonBits.Count == 0)
        {
            config.Hardware = CreateDefaultHardwareCalibration();
            changed = true;
        }

        if (config.ProtectedProcesses.Count == 0)
        {
            config.ProtectedProcesses = ["mu3", "amdaemon", "ongeki"];
            changed = true;
        }

        return changed;
    }

    private static bool CanWriteToDirectory(string dir)
    {
        try
        {
            string probe = Path.Combine(dir, $".write_test_{Guid.NewGuid():N}");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
