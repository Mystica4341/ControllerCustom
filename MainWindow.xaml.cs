using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LkickBridge.Models;
using LkickBridge.Native;
using LkickBridge.Services;
using Forms = System.Windows.Forms;
using WpfApplication = System.Windows.Application;
using WpfBrush = System.Windows.Media.Brush;
using WpfButton = System.Windows.Controls.Button;
using WpfColor = System.Windows.Media.Color;
using WpfMessageBox = System.Windows.MessageBox;

namespace LkickBridge;

public partial class MainWindow : Window
{
    private readonly BridgeCoordinator _coordinator;
    private readonly DispatcherTimer _uiTimer;
    private readonly Dictionary<ControllerButtonId, WpfButton> _deckButtons;
    private readonly Dictionary<ControllerButtonId, TextBlock> _learnerStatusLabels = new();
    private readonly Dictionary<ControllerButtonId, WpfButton> _learnerActionButtons = new();

    private Forms.NotifyIcon? _trayIcon;
    private bool _isReallyClosing;
    private bool _suppressUiEvents = true;
    private ControllerButtonId? _bindingKeyButton;

    public MainWindow(BridgeCoordinator coordinator)
    {
        _coordinator = coordinator;
        InitializeComponent();

        _deckButtons = new Dictionary<ControllerButtonId, WpfButton>
        {
            [ControllerButtonId.LeftSide] = BtnLeftSide,
            [ControllerButtonId.Left1] = BtnLeft1,
            [ControllerButtonId.Left2] = BtnLeft2,
            [ControllerButtonId.Left3] = BtnLeft3,
            [ControllerButtonId.Right1] = BtnRight1,
            [ControllerButtonId.Right2] = BtnRight2,
            [ControllerButtonId.Right3] = BtnRight3,
            [ControllerButtonId.RightSide] = BtnRightSide,
            [ControllerButtonId.LeftMenu] = BtnLeftMenu,
            [ControllerButtonId.RightMenu] = BtnRightMenu,
            [ControllerButtonId.Test] = BtnTest,
            [ControllerButtonId.Service] = BtnService
        };

        BuildBitLearnerRows();
        PopulateLeverChannelCombo();
        SetupTrayIcon();

        _coordinator.StateChanged += () => Dispatcher.BeginInvoke(RefreshStatusAndTray);
        _coordinator.ButtonLearned += OnButtonLearned;
        _coordinator.LeverCalibrated += OnLeverCalibrated;

        AdminElevateBtn.Visibility = Win32Window.IsRunningAsAdministrator()
            ? Visibility.Collapsed
            : Visibility.Visible;

        LoadConfigIntoUi();
        RefreshRunningApps();
        RefreshStatusAndTray();

        // 60 FPS UI visualizer refresh timer
        _uiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _uiTimer.Tick += UiTimer_Tick;
        _uiTimer.Start();
    }

    private void SetupTrayIcon()
    {
        _trayIcon = new Forms.NotifyIcon
        {
            Icon = CreateAppIcon(),
            Visible = true,
            Text = "LKICK IO4 Bridge"
        };

        _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(RestoreFromTray);
        RebuildTrayMenu();
    }

    private void RebuildTrayMenu()
    {
        if (_trayIcon is null) return;

        var menu = new Forms.ContextMenuStrip();
        var header = new Forms.ToolStripMenuItem($"LKICK Bridge — {_coordinator.Config.OperationMode}") { Enabled = false };
        menu.Items.Add(header);
        menu.Items.Add(new Forms.ToolStripSeparator());

        var openItem = new Forms.ToolStripMenuItem("Mở cửa sổ");
        openItem.Click += (_, _) => Dispatcher.Invoke(RestoreFromTray);
        menu.Items.Add(openItem);

        var modeMenu = new Forms.ToolStripMenuItem("Chế độ hoạt động");
        foreach (var mode in new[] { BridgeOperationMode.Auto, BridgeOperationMode.ForceOn, BridgeOperationMode.Paused })
        {
            var item = new Forms.ToolStripMenuItem(mode.ToString())
            {
                Checked = _coordinator.Config.OperationMode == mode
            };
            item.Click += (_, _) => Dispatcher.Invoke(() => _coordinator.SetOperationMode(mode));
            modeMenu.DropDownItems.Add(item);
        }
        menu.Items.Add(modeMenu);

        var profileMenu = new Forms.ToolStripMenuItem("Chọn Profile");
        foreach (var profile in _coordinator.Config.Profiles)
        {
            string pid = profile.Id;
            var pItem = new Forms.ToolStripMenuItem(profile.Name)
            {
                Checked = _coordinator.Config.ActiveProfileId == pid
            };
            pItem.Click += (_, _) => Dispatcher.Invoke(() =>
            {
                _coordinator.SelectProfile(pid);
                LoadProfilesDropdown();
            });
            profileMenu.DropDownItems.Add(pItem);
        }
        menu.Items.Add(profileMenu);

        menu.Items.Add(new Forms.ToolStripSeparator());
        var exitItem = new Forms.ToolStripMenuItem("Thoát hẳn (Exit)");
        exitItem.Click += (_, _) => Dispatcher.Invoke(ExitApplicationCompletely);
        menu.Items.Add(exitItem);

        _trayIcon.ContextMenuStrip = menu;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private static Icon CreateAppIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(System.Drawing.Color.FromArgb(15, 23, 42));
            using var borderPen = new System.Drawing.Pen(System.Drawing.Color.FromArgb(56, 189, 248), 3);
            g.DrawRectangle(borderPen, 2, 2, 27, 27);

            using var rBrush = new SolidBrush(System.Drawing.Color.FromArgb(239, 68, 68));
            using var gBrush = new SolidBrush(System.Drawing.Color.FromArgb(34, 197, 94));
            using var bBrush = new SolidBrush(System.Drawing.Color.FromArgb(59, 130, 246));
            g.FillRectangle(rBrush, 6, 10, 5, 12);
            g.FillRectangle(gBrush, 13, 10, 6, 12);
            g.FillRectangle(bBrush, 21, 10, 5, 12);
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var temp = System.Drawing.Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private void RestoreFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void ExitApplicationCompletely()
    {
        _isReallyClosing = true;
        _uiTimer.Stop();
        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }
        Close();
        WpfApplication.Current.Shutdown();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!_isReallyClosing && _coordinator.Config.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            Hide();
            _trayIcon?.ShowBalloonTip(
                1500,
                "LKICK IO4 Bridge",
                "Ứng dụng vẫn đang chạy nền ở System Tray. Chuột phải icon để thoát hẳn.",
                Forms.ToolTipIcon.Info);
            return;
        }

        _uiTimer.Stop();
        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }
    }

    private void BuildBitLearnerRows()
    {
        var rows = new List<UIElement>();
        foreach (var btnId in ControllerButtonMetadata.All)
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(165) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var nameTxt = new TextBlock
            {
                Text = ControllerButtonMetadata.DisplayName(btnId),
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 12.5
            };
            Grid.SetColumn(nameTxt, 0);

            var statusTxt = new TextBlock
            {
                Text = "Bit: --",
                VerticalAlignment = VerticalAlignment.Center,
                FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                FontSize = 12,
                Foreground = new SolidColorBrush(WpfColor.FromRgb(184, 197, 214))
            };
            Grid.SetColumn(statusTxt, 1);
            _learnerStatusLabels[btnId] = statusTxt;

            var learnBtn = new WpfButton
            {
                Content = "Học nút",
                Style = (Style)WpfApplication.Current.Resources["ActionButtonStyle"],
                Padding = new Thickness(10, 4, 10, 4),
                FontSize = 11.5,
                Tag = btnId
            };
            learnBtn.Click += LearnBitBtn_Click;
            Grid.SetColumn(learnBtn, 2);
            _learnerActionButtons[btnId] = learnBtn;

            grid.Children.Add(nameTxt);
            grid.Children.Add(statusTxt);
            grid.Children.Add(learnBtn);

            var border = new Border
            {
                Background = new SolidColorBrush(WpfColor.FromRgb(15, 19, 28)),
                BorderBrush = new SolidColorBrush(WpfColor.FromRgb(44, 54, 77)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 6, 6),
                Child = grid
            };
            rows.Add(border);
        }

        BitLearnerItems.ItemsSource = rows;
    }

    private void PopulateLeverChannelCombo()
    {
        LeverChannelCombo.Items.Clear();
        for (int i = 0; i < 8; i++)
        {
            LeverChannelCombo.Items.Add($"ADC[{i}]");
        }
    }

    private void LoadConfigIntoUi()
    {
        _suppressUiEvents = true;
        try
        {
            LoadProfilesDropdown();
            LoadSelectedProfileDetails();
            LoadHardwareCalibrationUi();
            LoadSettingsUi();
        }
        finally
        {
            _suppressUiEvents = false;
        }
    }

    private void LoadProfilesDropdown()
    {
        bool prev = _suppressUiEvents;
        _suppressUiEvents = true;
        try
        {
            ProfileCombo.ItemsSource = null;
            ProfileCombo.ItemsSource = _coordinator.Config.Profiles;
            ProfileCombo.SelectedItem = _coordinator.GetSelectedProfile();
            DeleteProfileBtn.IsEnabled = _coordinator.Config.Profiles.Count > 1;
        }
        finally
        {
            _suppressUiEvents = prev;
        }
    }

    private void LoadSelectedProfileDetails()
    {
        bool prev = _suppressUiEvents;
        _suppressUiEvents = true;
        try
        {
            var profile = _coordinator.GetSelectedProfile();
            ProfileNameBox.Text = profile.Name;
            ProfileDescBox.Text = profile.Description;

            TargetProcList.ItemsSource = null;
            TargetProcList.ItemsSource = profile.TargetProcesses.ToList();

            foreach (ComboBoxItem item in LeverModeCombo.Items)
            {
                if (item.Tag?.ToString() == profile.Lever.Mode.ToString())
                {
                    LeverModeCombo.SelectedItem = item;
                    break;
                }
            }

            LeverInvertCheck.IsChecked = profile.Lever.Invert;
            LeverSensSlider.Value = Math.Clamp(profile.Lever.Sensitivity, 0.2, 6.0);
            LeverDeadzoneSlider.Value = Math.Clamp(profile.Lever.DeadzonePercent, 0.0, 10.0);
            LeverSmoothingSlider.Value = Math.Clamp(profile.Lever.Smoothing, 0.0, 0.80);
            LeverAbsMinSlider.Value = Math.Clamp(profile.Lever.AbsoluteMinScreenPercent, 0.0, 45.0);
            LeverAbsMaxSlider.Value = Math.Clamp(profile.Lever.AbsoluteMaxScreenPercent, 55.0, 100.0);

            UpdateLeverSliderLabels(profile.Lever);
            UpdateDeckButtonContents(null);
        }
        finally
        {
            _suppressUiEvents = prev;
        }
    }

    private void UpdateLeverSliderLabels(LeverSettings lever)
    {
        LeverSensValueText.Text = $"{lever.Sensitivity:F2}x";
        LeverDeadzoneText.Text = $"{lever.DeadzonePercent:F1}%";
        LeverSmoothingText.Text = $"{lever.Smoothing:F2}";
        LeverAbsMinText.Text = $"{lever.AbsoluteMinScreenPercent:F0}%";
        LeverAbsMaxText.Text = $"{lever.AbsoluteMaxScreenPercent:F0}%";

        RelativeLeverPanel.Visibility = lever.Mode == LeverOutputMode.RelativeMouseX ? Visibility.Visible : Visibility.Collapsed;
        AbsoluteLeverPanel.Visibility = lever.Mode == LeverOutputMode.AbsoluteScreenX ? Visibility.Visible : Visibility.Collapsed;

        LeverModeShortText.Text = lever.Mode switch
        {
            LeverOutputMode.Off => "OFF",
            LeverOutputMode.RelativeMouseX => "REL MOUSE",
            LeverOutputMode.AbsoluteScreenX => "ABS X",
            _ => "OFF"
        };
    }

    private void LoadHardwareCalibrationUi()
    {
        var hw = _coordinator.Config.Hardware;
        LeverChannelCombo.SelectedIndex = Math.Clamp(hw.LeverAdcChannel, 0, 7);
        HardwareInvertCheck.IsChecked = hw.LeverHardwareInvert;
        CalibRangeText.Text = $"Min: 0x{hw.LeverMin:X4} ({hw.LeverMin}) — Max: 0x{hw.LeverMax:X4} ({hw.LeverMax})";

        foreach (var btnId in ControllerButtonMetadata.All)
        {
            if (!_learnerStatusLabels.TryGetValue(btnId, out var lbl)) continue;
            if (hw.ButtonBits.TryGetValue(btnId, out var map) && map.BitIndex >= 0)
            {
                string pol = map.ActiveHigh ? "High" : "Low";
                int word = map.BitIndex / 16;
                int bitInWord = map.BitIndex % 16;
                lbl.Text = $"Bit {map.BitIndex,2} (btn[{word}]<<{bitInWord,2}) · {pol}";
            }
            else
            {
                lbl.Text = "Chưa học";
            }

            if (_learnerActionButtons.TryGetValue(btnId, out var btn))
            {
                bool isLearning = _coordinator.LearningButton == btnId;
                btn.Content = isLearning ? "Đang chờ bấm..." : "Học nút";
            }
        }
    }

    private void LoadSettingsUi()
    {
        var cfg = _coordinator.Config;
        ProtectedProcList.ItemsSource = null;
        ProtectedProcList.ItemsSource = cfg.ProtectedProcesses.ToList();

        VidBox.Text = $"{cfg.Hardware.VendorId:X4}";
        PidBox.Text = $"{cfg.Hardware.ProductId:X4}";

        foreach (ComboBoxItem item in ReportOffsetCombo.Items)
        {
            if (item.Tag?.ToString() == cfg.Hardware.ReportOffsetOverride.ToString())
            {
                ReportOffsetCombo.SelectedItem = item;
                break;
            }
        }

        MinimizeToTrayCheck.IsChecked = cfg.MinimizeToTrayOnClose;
        ConfigPathText.Text = _coordinator.ConfigPath;
    }

    private void RefreshStatusAndTray()
    {
        var status = _coordinator.DeviceStatus;
        DeviceStatusText.Text = status switch
        {
            DeviceConnectionStatus.Connected => "LKICK Đã kết nối",
            DeviceConnectionStatus.ReleasedForProtectedGame => "Đã nhả HID (O.N.G.E.K.I.)",
            DeviceConnectionStatus.Error => "Lỗi mở HID",
            _ => "Chưa kết nối"
        };

        var dotColor = status switch
        {
            DeviceConnectionStatus.Connected => WpfColor.FromRgb(34, 197, 94),
            DeviceConnectionStatus.ReleasedForProtectedGame => WpfColor.FromRgb(245, 158, 11),
            _ => WpfColor.FromRgb(239, 68, 68)
        };

        DeviceStatusDot.Fill = new SolidColorBrush(dotColor);
        DeviceStatusBadge.BorderBrush = new SolidColorBrush(dotColor);

        RuntimeStatusText.Text = _coordinator.RuntimeStatusText;

        // Highlight active operation mode button
        HighlightModeButton(ModeAutoBtn, _coordinator.Config.OperationMode == BridgeOperationMode.Auto, WpfColor.FromRgb(2, 132, 199));
        HighlightModeButton(ModeForceBtn, _coordinator.Config.OperationMode == BridgeOperationMode.ForceOn, WpfColor.FromRgb(22, 163, 74));
        HighlightModeButton(ModePauseBtn, _coordinator.Config.OperationMode == BridgeOperationMode.Paused, WpfColor.FromRgb(217, 119, 6));

        LoadHardwareCalibrationUi();
        RebuildTrayMenu();
    }

    private static void HighlightModeButton(WpfButton btn, bool active, WpfColor activeColor)
    {
        btn.Background = active
            ? new SolidColorBrush(activeColor)
            : new SolidColorBrush(Colors.Transparent);
        btn.FontWeight = active ? FontWeights.Bold : FontWeights.Normal;
    }

    private void UiTimer_Tick(object? sender, EventArgs e)
    {
        var snap = _coordinator.LatestSnapshot;
        if (snap is null || _coordinator.DeviceStatus != DeviceConnectionStatus.Connected)
        {
            PollRateText.Text = "";
            UpdateDeckButtonContents(null);
            return;
        }

        PollRateText.Text = $"{snap.PollRateHz:F0} Hz";
        UpdateDeckButtonContents(snap);
        UpdateLeverVisual(snap);
        UpdateRawHidInspector(snap);
    }

    private void UpdateDeckButtonContents(HardwareSnapshot? snap)
    {
        var profile = _coordinator.GetSelectedProfile();

        foreach (var kv in _deckButtons)
        {
            var btnId = kv.Key;
            var btn = kv.Value;

            bool isPressed = snap is not null && snap.PressedButtons.TryGetValue(btnId, out bool p) && p;
            bool isBindingTarget = _bindingKeyButton == btnId;
            ushort vk = profile.KeyBindings.TryGetValue(btnId, out ushort k) ? k : (ushort)0;
            string keyLabel = Win32Input.GetKeyDisplayName(vk);

            var baseColor = GetButtonThemeColor(btnId);
            if (isBindingTarget)
            {
                btn.Background = new SolidColorBrush(WpfColor.FromRgb(30, 58, 138));
                btn.BorderBrush = new SolidColorBrush(WpfColor.FromRgb(56, 189, 248));
                btn.BorderThickness = new Thickness(2);
            }
            else if (isPressed)
            {
                btn.Background = new SolidColorBrush(baseColor);
                btn.BorderBrush = new SolidColorBrush(Colors.White);
                btn.BorderThickness = new Thickness(2);
            }
            else
            {
                btn.Background = new SolidColorBrush(WpfColor.FromArgb(48, baseColor.R, baseColor.G, baseColor.B));
                btn.BorderBrush = new SolidColorBrush(WpfColor.FromArgb(165, baseColor.R, baseColor.G, baseColor.B));
                btn.BorderThickness = new Thickness(1.2);
            }

            bool isMini = btnId is ControllerButtonId.LeftMenu or ControllerButtonId.RightMenu or ControllerButtonId.Test or ControllerButtonId.Service;
            var stack = new StackPanel { HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
            stack.Children.Add(new TextBlock
            {
                Text = ControllerButtonMetadata.ShortLabel(btnId),
                FontSize = isMini ? 9.5 : 11,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(isPressed ? Colors.White : WpfColor.FromRgb(203, 213, 225)),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center
            });
            stack.Children.Add(new TextBlock
            {
                Text = isBindingTarget ? "..." : keyLabel,
                FontSize = isMini ? 10 : 15,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Colors.White),
                Margin = new Thickness(0, isMini ? 0 : 4, 0, 0),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center
            });

            btn.Content = stack;
        }
    }

    private static WpfColor GetButtonThemeColor(ControllerButtonId id) => id switch
    {
        ControllerButtonId.Left1 or ControllerButtonId.Right1 => WpfColor.FromRgb(239, 68, 68),
        ControllerButtonId.Left2 or ControllerButtonId.Right2 => WpfColor.FromRgb(34, 197, 94),
        ControllerButtonId.Left3 or ControllerButtonId.Right3 => WpfColor.FromRgb(59, 130, 246),
        ControllerButtonId.LeftSide or ControllerButtonId.RightSide => WpfColor.FromRgb(245, 158, 11),
        _ => WpfColor.FromRgb(100, 116, 139)
    };

    private void UpdateLeverVisual(HardwareSnapshot snap)
    {
        double width = Math.Max(40, LeverTrackCanvas.ActualWidth);
        LeverRail.Width = width;
        double thumbTravel = Math.Max(0, width - LeverThumb.Width);
        double left = snap.LeverNormalized * thumbTravel;
        Canvas.SetLeft(LeverThumb, left);

        LeverPercentText.Text = $"{snap.LeverNormalized * 100.0:F1}%";
        LeverRawText.Text = $"Raw: 0x{snap.LeverRaw:X4}";
    }

    private void LeverTrackCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (LeverRail is null) return;
        LeverRail.Width = Math.Max(40, LeverTrackCanvas.ActualWidth);
    }

    private void UpdateRawHidInspector(HardwareSnapshot snap)
    {
        ushort b0 = (ushort)(snap.RawButtons & 0xFFFF);
        ushort b1 = (ushort)((snap.RawButtons >> 16) & 0xFFFF);
        RawButtonsSummaryText.Text = $"buttons[0]=0x{b0:X4}  buttons[1]=0x{b1:X4}  (offset=+{snap.PayloadOffset}, len={snap.RawReport.Length}B)";

        var activeBits = new List<int>();
        for (int i = 0; i < 32; i++)
        {
            if (((snap.RawButtons >> i) & 1u) != 0) activeBits.Add(i);
        }
        RawActiveBitsText.Text = activeBits.Count == 0
            ? "Bits=1: (none)"
            : $"Bits=1: {string.Join(", ", activeBits)}";

        var adcSb = new StringBuilder("ADCs: ");
        for (int i = 0; i < snap.Adcs.Length; i++)
        {
            if (i > 0) adcSb.Append("  ");
            adcSb.Append($"[{i}]=0x{snap.Adcs[i]:X4}");
        }
        RawAdcsText.Text = adcSb.ToString();

        var hexSb = new StringBuilder();
        for (int i = 0; i < snap.RawReport.Length; i++)
        {
            if (i > 0 && i % 16 == 0) hexSb.AppendLine();
            else if (i > 0) hexSb.Append(' ');
            hexSb.Append($"{snap.RawReport[i]:X2}");
        }
        RawHexDumpText.Text = hexSb.ToString();
    }

    // --- HEADER & MODE EVENTS ---
    private void ModeAutoBtn_Click(object sender, RoutedEventArgs e) => _coordinator.SetOperationMode(BridgeOperationMode.Auto);
    private void ModeForceBtn_Click(object sender, RoutedEventArgs e) => _coordinator.SetOperationMode(BridgeOperationMode.ForceOn);
    private void ModePauseBtn_Click(object sender, RoutedEventArgs e) => _coordinator.SetOperationMode(BridgeOperationMode.Paused);

    private void AdminElevateBtn_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exePath)) return;

            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = true,
                Verb = "runas"
            };
            Process.Start(psi);
            ExitApplicationCompletely();
        }
        catch
        {
            // User canceled UAC prompt
        }
    }

    // --- PROFILE EVENTS ---
    private void ProfileCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        if (ProfileCombo.SelectedItem is ControllerProfile selected)
        {
            CancelKeyBinding();
            _coordinator.SelectProfile(selected.Id);
            LoadSelectedProfileDetails();
        }
    }

    private void DuplicateProfileBtn_Click(object sender, RoutedEventArgs e)
    {
        var current = _coordinator.GetSelectedProfile();
        var copy = current.Clone($"{current.Name} (Copy)");
        _coordinator.Config.Profiles.Add(copy);
        _coordinator.SelectProfile(copy.Id);
        LoadConfigIntoUi();
    }

    private void DeleteProfileBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_coordinator.Config.Profiles.Count <= 1) return;
        var current = _coordinator.GetSelectedProfile();
        if (WpfMessageBox.Show($"Xóa profile \"{current.Name}\"?", "Xác nhận", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        _coordinator.Config.Profiles.Remove(current);
        _coordinator.SelectProfile(_coordinator.Config.Profiles[0].Id);
        LoadConfigIntoUi();
    }

    private void ProfileMeta_Changed(object sender, TextChangedEventArgs e)
    {
        if (_suppressUiEvents) return;
        var profile = _coordinator.GetSelectedProfile();
        profile.Name = string.IsNullOrWhiteSpace(ProfileNameBox.Text) ? "Unnamed Profile" : ProfileNameBox.Text.Trim();
        profile.Description = ProfileDescBox.Text.Trim();
        _coordinator.SaveConfig();
        ProfileCombo.Items.Refresh();
        RebuildTrayMenu();
    }

    private void AddTargetProcBtn_Click(object sender, RoutedEventArgs e)
    {
        AddTargetProcessToSelectedProfile(AddTargetProcBox.Text);
        AddTargetProcBox.Clear();
    }

    private void RemoveTargetProcBtn_Click(object sender, RoutedEventArgs e)
    {
        if (TargetProcList.SelectedItem is string item)
        {
            var profile = _coordinator.GetSelectedProfile();
            profile.TargetProcesses.Remove(item);
            _coordinator.SaveConfig();
            TargetProcList.ItemsSource = profile.TargetProcesses.ToList();
        }
    }

    private void RefreshRunningAppsBtn_Click(object sender, RoutedEventArgs e) => RefreshRunningApps();

    private void RefreshRunningApps()
    {
        RunningAppsCombo.ItemsSource = Win32Window.GetRunningWindowedProcesses();
        if (RunningAppsCombo.Items.Count > 0)
        {
            RunningAppsCombo.SelectedIndex = 0;
        }
    }

    private void AddSelectedRunningAppBtn_Click(object sender, RoutedEventArgs e)
    {
        if (RunningAppsCombo.SelectedItem is string procName)
        {
            AddTargetProcessToSelectedProfile(procName);
        }
    }

    private void AddTargetProcessToSelectedProfile(string rawName)
    {
        string normalized = Win32Window.NormalizeProcessName(rawName);
        if (string.IsNullOrWhiteSpace(normalized)) return;

        var profile = _coordinator.GetSelectedProfile();
        if (!profile.TargetProcesses.Any(p => string.Equals(p, normalized, StringComparison.OrdinalIgnoreCase)))
        {
            profile.TargetProcesses.Add(normalized);
            _coordinator.SaveConfig();
            TargetProcList.ItemsSource = profile.TargetProcesses.ToList();
        }
    }

    // --- INTERACTIVE DECK KEY BINDING ---
    private void DeckButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is WpfButton btn && Enum.TryParse<ControllerButtonId>(btn.Tag?.ToString(), out var btnId))
        {
            _bindingKeyButton = btnId;
            BindPromptText.Text = $"Gán phím cho {ControllerButtonMetadata.DisplayName(btnId)}: bấm phím bất kỳ...";
            BindPromptBanner.Visibility = Visibility.Visible;
            UpdateDeckButtonContents(_coordinator.LatestSnapshot);
        }
    }

    private void ClearBindingBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_bindingKeyButton.HasValue)
        {
            var profile = _coordinator.GetSelectedProfile();
            profile.KeyBindings[_bindingKeyButton.Value] = 0;
            _coordinator.SaveConfig();
            CancelKeyBinding();
        }
    }

    private void CancelBindingBtn_Click(object sender, RoutedEventArgs e) => CancelKeyBinding();

    private void CancelKeyBinding()
    {
        _bindingKeyButton = null;
        BindPromptBanner.Visibility = Visibility.Collapsed;
        UpdateDeckButtonContents(_coordinator.LatestSnapshot);
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (!_bindingKeyButton.HasValue) return;

        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        ushort vk = WpfKeyToVirtualKey(key);
        if (vk == 0) return;

        var profile = _coordinator.GetSelectedProfile();
        profile.KeyBindings[_bindingKeyButton.Value] = vk;
        _coordinator.SaveConfig();

        e.Handled = true;
        CancelKeyBinding();
    }

    private static ushort WpfKeyToVirtualKey(Key key) => key switch
    {
        Key.LeftShift => 0xA0,
        Key.RightShift => 0xA1,
        Key.LeftCtrl => 0xA2,
        Key.RightCtrl => 0xA3,
        Key.LeftAlt => 0xA4,
        Key.RightAlt => 0xA5,
        _ => (ushort)KeyInterop.VirtualKeyFromKey(key)
    };

    // --- LEVER PROFILE SETTINGS ---
    private void LeverSetting_Changed(object sender, RoutedEventArgs e) => SaveLeverSettingsFromUi();
    private void LeverSlider_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) => SaveLeverSettingsFromUi();

    private void SaveLeverSettingsFromUi()
    {
        if (_suppressUiEvents || _coordinator is null || LeverModeCombo is null) return;
        var profile = _coordinator.GetSelectedProfile();

        if (LeverModeCombo.SelectedItem is ComboBoxItem item &&
            Enum.TryParse<LeverOutputMode>(item.Tag?.ToString(), out var mode))
        {
            profile.Lever.Mode = mode;
        }

        profile.Lever.Invert = LeverInvertCheck.IsChecked == true;
        profile.Lever.Sensitivity = Math.Round(LeverSensSlider.Value, 2);
        profile.Lever.DeadzonePercent = Math.Round(LeverDeadzoneSlider.Value, 1);
        profile.Lever.Smoothing = Math.Round(LeverSmoothingSlider.Value, 2);
        profile.Lever.AbsoluteMinScreenPercent = Math.Round(LeverAbsMinSlider.Value, 0);
        profile.Lever.AbsoluteMaxScreenPercent = Math.Round(LeverAbsMaxSlider.Value, 0);

        UpdateLeverSliderLabels(profile.Lever);
        _coordinator.SaveConfig();
    }

    // --- HARDWARE CALIBRATION & BIT LEARNER ---
    private void LearnBitBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is WpfButton btn && btn.Tag is ControllerButtonId btnId)
        {
            if (_coordinator.LearningButton == btnId)
            {
                _coordinator.CancelLearningButton();
            }
            else
            {
                _coordinator.StartLearningButton(btnId);
            }
            LoadHardwareCalibrationUi();
        }
    }

    private void OnButtonLearned(ControllerButtonId btnId, int bitIndex, bool activeHigh)
    {
        Dispatcher.BeginInvoke(() =>
        {
            LoadHardwareCalibrationUi();
            RuntimeStatusText.Text = $"Đã học xong {ControllerButtonMetadata.DisplayName(btnId)} -> Bit {bitIndex} ({(activeHigh ? "Active-High" : "Active-Low")})";
        });
    }

    private void CaptureIdlePolarityBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_coordinator.LatestSnapshot is null)
        {
            WpfMessageBox.Show("Chưa nhận được dữ liệu từ controller. Hãy cắm LKICK trước.", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _coordinator.CaptureIdleBaselinePolarity();
        LoadHardwareCalibrationUi();
    }

    private void ResetHardwareBtn_Click(object sender, RoutedEventArgs e)
    {
        _coordinator.ResetHardwareCalibrationToDefaults();
        LoadHardwareCalibrationUi();
    }

    private void LeverChannelCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || LeverChannelCombo.SelectedIndex < 0) return;
        _coordinator.Config.Hardware.LeverAdcChannel = LeverChannelCombo.SelectedIndex;
        _coordinator.SaveConfig();
    }

    private void HardwareInvertCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _coordinator.Config.Hardware.LeverHardwareInvert = HardwareInvertCheck.IsChecked == true;
        _coordinator.SaveConfig();
    }

    private void StartLeverCalibBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_coordinator.DeviceStatus != DeviceConnectionStatus.Connected)
        {
            WpfMessageBox.Show("Hãy cắm controller LKICK trước khi calib cần gạt.", "Chưa kết nối", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _coordinator.StartLeverCalibration();
        StartLeverCalibBtn.Visibility = Visibility.Collapsed;
        FinishLeverCalibBtn.Visibility = Visibility.Visible;
        CancelLeverCalibBtn.Visibility = Visibility.Visible;
    }

    private void FinishLeverCalibBtn_Click(object sender, RoutedEventArgs e)
    {
        bool ok = _coordinator.FinishLeverCalibration();
        StartLeverCalibBtn.Visibility = Visibility.Visible;
        FinishLeverCalibBtn.Visibility = Visibility.Collapsed;
        CancelLeverCalibBtn.Visibility = Visibility.Collapsed;

        if (!ok)
        {
            WpfMessageBox.Show("Chưa thấy cần gạt di chuyển đủ biên độ. Hãy thử lại và gạt hết sang trái rồi hết sang phải.", "Calib chưa lưu", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void CancelLeverCalibBtn_Click(object sender, RoutedEventArgs e)
    {
        _coordinator.CancelLeverCalibration();
        StartLeverCalibBtn.Visibility = Visibility.Visible;
        FinishLeverCalibBtn.Visibility = Visibility.Collapsed;
        CancelLeverCalibBtn.Visibility = Visibility.Collapsed;
    }

    private void OnLeverCalibrated(ushort minVal, ushort maxVal)
    {
        Dispatcher.BeginInvoke(() =>
        {
            LoadHardwareCalibrationUi();
            RuntimeStatusText.Text = $"Đã lưu calib cần gạt: Min=0x{minVal:X4}, Max=0x{maxVal:X4}";
        });
    }

    // --- SETTINGS & O.N.G.E.K.I. PROTECTION ---
    private void AddProtectedProcBtn_Click(object sender, RoutedEventArgs e)
    {
        string normalized = Win32Window.NormalizeProcessName(AddProtectedProcBox.Text);
        if (string.IsNullOrWhiteSpace(normalized)) return;

        if (!_coordinator.Config.ProtectedProcesses.Any(p => string.Equals(p, normalized, StringComparison.OrdinalIgnoreCase)))
        {
            _coordinator.Config.ProtectedProcesses.Add(normalized);
            _coordinator.SaveConfig();
            ProtectedProcList.ItemsSource = _coordinator.Config.ProtectedProcesses.ToList();
        }
        AddProtectedProcBox.Clear();
    }

    private void RemoveProtectedProcBtn_Click(object sender, RoutedEventArgs e)
    {
        if (ProtectedProcList.SelectedItem is string item)
        {
            _coordinator.Config.ProtectedProcesses.Remove(item);
            _coordinator.SaveConfig();
            ProtectedProcList.ItemsSource = _coordinator.Config.ProtectedProcesses.ToList();
        }
    }

    private void ApplyHidSettingsBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!ushort.TryParse(VidBox.Text.Trim(), System.Globalization.NumberStyles.HexNumber, null, out ushort vid) ||
            !ushort.TryParse(PidBox.Text.Trim(), System.Globalization.NumberStyles.HexNumber, null, out ushort pid))
        {
            WpfMessageBox.Show("VID và PID phải là số Hex 4 ký tự (VD: 0CA3 và 0021).", "Sai định dạng", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _coordinator.Config.Hardware.VendorId = vid;
        _coordinator.Config.Hardware.ProductId = pid;

        if (ReportOffsetCombo.SelectedItem is ComboBoxItem item &&
            int.TryParse(item.Tag?.ToString(), out int offset))
        {
            _coordinator.Config.Hardware.ReportOffsetOverride = offset;
        }

        _coordinator.SaveConfig();
        _coordinator.ForceReconnectDevice();
    }

    private void MinimizeToTrayCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_suppressUiEvents) return;
        _coordinator.Config.MinimizeToTrayOnClose = MinimizeToTrayCheck.IsChecked == true;
        _coordinator.SaveConfig();
    }

    private void OpenConfigFolderBtn_Click(object sender, RoutedEventArgs e)
    {
        string? dir = Path.GetDirectoryName(_coordinator.ConfigPath);
        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
        {
            Process.Start(new ProcessStartInfo { FileName = dir, UseShellExecute = true });
        }
    }
}
