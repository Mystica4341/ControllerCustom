using LkickBridge.Models;
using LkickBridge.Native;

namespace LkickBridge.Services;

public sealed class BridgeCoordinator : IDisposable
{
    private readonly ConfigService _configService;
    private readonly HidDeviceReader _hidReader;
    private readonly InputRemapper _remapper;
    private readonly ProcessWatcher _processWatcher;
    private readonly object _stateLock = new();

    private AppConfig _config;
    private ControllerProfile? _effectiveProfile;
    private bool _isRemappingActive;
    private string _runtimeStatusText = "Đang khởi động...";

    // Latest hardware snapshot for UI polling (60fps)
    private HardwareSnapshot? _latestSnapshot;

    // Interactive Button Learning state
    private ControllerButtonId? _learningButton;
    private uint? _learningBaselineMask;

    // Interactive Lever Min/Max Calibration state
    private bool _isCalibratingLever;
    private ushort _calObservedMin = ushort.MaxValue;
    private ushort _calObservedMax = ushort.MinValue;

    public AppConfig Config => _config;
    public string ConfigPath => _configService.ConfigPath;
    public DeviceConnectionStatus DeviceStatus => _hidReader.Status;
    public string DeviceStatusMessage => _hidReader.StatusMessage;
    public HidDeviceInfo? ConnectedDevice => _hidReader.ConnectedDevice;
    public string? ForegroundProcess => _processWatcher.ForegroundProcess;
    public bool IsProtectedGameRunning => _processWatcher.IsProtectedProcessRunning;
    public string? ProtectedGameName => _processWatcher.MatchedProtectedProcess;
    public bool IsRemappingActive => _isRemappingActive;
    public ControllerProfile? EffectiveProfile => _effectiveProfile;
    public string RuntimeStatusText => _runtimeStatusText;
    public HardwareSnapshot? LatestSnapshot => Volatile.Read(ref _latestSnapshot);
    public ControllerButtonId? LearningButton => _learningButton;
    public bool IsCalibratingLever => _isCalibratingLever;

    public event Action? StateChanged;
    public event Action<ControllerButtonId, int, bool>? ButtonLearned;
    public event Action<ushort, ushort>? LeverCalibrated;

    public BridgeCoordinator()
    {
        _configService = new ConfigService();
        _config = _configService.LoadOrCreateDefault();
        _remapper = new InputRemapper();
        _hidReader = new HidDeviceReader(() => _config.Hardware);
        _processWatcher = new ProcessWatcher(() => _config.ProtectedProcesses);

        _hidReader.ReportReceived += OnHidReportReceived;
        _hidReader.StatusChanged += OnDeviceStatusChanged;
        _processWatcher.ForegroundProcessChanged += OnForegroundProcessChanged;
        _processWatcher.ProtectedProcessStateChanged += OnProtectedProcessChanged;
    }

    public void Start()
    {
        EvaluateRoutingState();
        _processWatcher.Start();
        _hidReader.Start();
    }

    public ControllerProfile GetSelectedProfile()
    {
        lock (_stateLock)
        {
            return _config.Profiles.FirstOrDefault(p => p.Id == _config.ActiveProfileId)
                   ?? _config.Profiles[0];
        }
    }

    public void SelectProfile(string profileId)
    {
        lock (_stateLock)
        {
            if (_config.Profiles.Any(p => p.Id == profileId))
            {
                _config.ActiveProfileId = profileId;
                _configService.Save(_config);
            }
        }
        EvaluateRoutingState();
    }

    public void SetOperationMode(BridgeOperationMode mode)
    {
        lock (_stateLock)
        {
            _config.OperationMode = mode;
            _configService.Save(_config);
        }
        EvaluateRoutingState();
    }

    public void SaveConfig()
    {
        lock (_stateLock)
        {
            _configService.Save(_config);
        }
        EvaluateRoutingState();
    }

    public void ForceReconnectDevice()
    {
        _hidReader.ForceReconnect();
    }

    public void StartLearningButton(ControllerButtonId buttonId)
    {
        lock (_stateLock)
        {
            _learningButton = buttonId;
            _learningBaselineMask = LatestSnapshot?.RawButtons;
            _remapper.ReleaseAll();
        }
        EvaluateRoutingState();
    }

    public void CancelLearningButton()
    {
        lock (_stateLock)
        {
            _learningButton = null;
            _learningBaselineMask = null;
        }
        EvaluateRoutingState();
    }

    public void StartLeverCalibration()
    {
        lock (_stateLock)
        {
            _isCalibratingLever = true;
            _calObservedMin = ushort.MaxValue;
            _calObservedMax = ushort.MinValue;
            _remapper.ReleaseAll();
        }
        EvaluateRoutingState();
    }

    public bool FinishLeverCalibration()
    {
        bool saved = false;
        ushort minVal = 0;
        ushort maxVal = 0;

        lock (_stateLock)
        {
            _isCalibratingLever = false;
            if (_calObservedMax > _calObservedMin + 64)
            {
                _config.Hardware.LeverMin = _calObservedMin;
                _config.Hardware.LeverMax = _calObservedMax;
                minVal = _calObservedMin;
                maxVal = _calObservedMax;
                _configService.Save(_config);
                saved = true;
            }
        }

        EvaluateRoutingState();
        if (saved)
        {
            LeverCalibrated?.Invoke(minVal, maxVal);
        }
        return saved;
    }

    public void CancelLeverCalibration()
    {
        lock (_stateLock)
        {
            _isCalibratingLever = false;
        }
        EvaluateRoutingState();
    }

    public void CaptureIdleBaselinePolarity()
    {
        var snap = LatestSnapshot;
        if (snap is null)
        {
            return;
        }

        lock (_stateLock)
        {
            foreach (var kv in _config.Hardware.ButtonBits)
            {
                if (kv.Value.BitIndex >= 0 && kv.Value.BitIndex < 32)
                {
                    bool restingBit = ((snap.RawButtons >> kv.Value.BitIndex) & 1u) != 0;
                    // If resting bit is 1, pressing pulls it to 0 -> ActiveHigh = false
                    kv.Value.ActiveHigh = !restingBit;
                }
            }
            _configService.Save(_config);
        }

        StateChanged?.Invoke();
    }

    public void ResetHardwareCalibrationToDefaults()
    {
        lock (_stateLock)
        {
            _config.Hardware = ConfigService.CreateDefaultHardwareCalibration();
            _configService.Save(_config);
        }
        StateChanged?.Invoke();
    }

    private void OnHidReportReceived(HardwareSnapshot snapshot)
    {
        Volatile.Write(ref _latestSnapshot, snapshot);

        // Handle interactive button learning
        ControllerButtonId? learnTarget = null;
        int learnedBit = -1;
        bool learnedActiveHigh = true;

        lock (_stateLock)
        {
            if (_learningButton.HasValue)
            {
                if (!_learningBaselineMask.HasValue)
                {
                    _learningBaselineMask = snapshot.RawButtons;
                }
                else
                {
                    uint diff = snapshot.RawButtons ^ _learningBaselineMask.Value;
                    if (diff != 0)
                    {
                        for (int bit = 0; bit < 32; bit++)
                        {
                            if (((diff >> bit) & 1u) != 0)
                            {
                                learnedBit = bit;
                                learnedActiveHigh = ((snapshot.RawButtons >> bit) & 1u) != 0;
                                learnTarget = _learningButton.Value;
                                _config.Hardware.ButtonBits[learnTarget.Value] = new ButtonBitMapping
                                {
                                    BitIndex = learnedBit,
                                    ActiveHigh = learnedActiveHigh
                                };
                                _learningButton = null;
                                _learningBaselineMask = null;
                                _configService.Save(_config);
                                break;
                            }
                        }
                    }
                }
            }

            if (_isCalibratingLever)
            {
                if (snapshot.LeverRaw < _calObservedMin) _calObservedMin = snapshot.LeverRaw;
                if (snapshot.LeverRaw > _calObservedMax) _calObservedMax = snapshot.LeverRaw;
            }
        }

        if (learnTarget.HasValue)
        {
            EvaluateRoutingState();
            ButtonLearned?.Invoke(learnTarget.Value, learnedBit, learnedActiveHigh);
            return;
        }

        if (_isRemappingActive && _effectiveProfile is not null)
        {
            _remapper.ProcessSnapshot(snapshot, _effectiveProfile);
        }
    }

    private void OnDeviceStatusChanged(DeviceConnectionStatus status, string message, HidDeviceInfo? device)
    {
        if (status != DeviceConnectionStatus.Connected)
        {
            _remapper.ReleaseAll();
        }
        EvaluateRoutingState();
    }

    private void OnForegroundProcessChanged(string? procName)
    {
        EvaluateRoutingState();
    }

    private void OnProtectedProcessChanged(bool running, string? procName)
    {
        if (running)
        {
            _remapper.ReleaseAll();
            _hidReader.SetSuspended(true, $"Đã nhả HID hoàn toàn vì phát hiện {procName}.exe đang chạy");
        }
        else
        {
            _hidReader.SetSuspended(false);
        }

        EvaluateRoutingState();
    }

    public void EvaluateRoutingState()
    {
        bool shouldBeActive = false;
        ControllerProfile? chosenProfile = null;
        string statusText;

        lock (_stateLock)
        {
            if (_processWatcher.IsProtectedProcessRunning)
            {
                shouldBeActive = false;
                statusText = $"Tạm dừng — Đã nhả HID cho {_processWatcher.MatchedProtectedProcess}.exe";
            }
            else if (_learningButton.HasValue)
            {
                shouldBeActive = false;
                statusText = $"Đang học nút {ControllerButtonMetadata.DisplayName(_learningButton.Value)} — hãy bấm nút trên controller...";
            }
            else if (_isCalibratingLever)
            {
                shouldBeActive = false;
                statusText = "Đang calib cần gạt — hãy gạt hết sang trái và phải rồi bấm Lưu";
            }
            else if (_config.OperationMode == BridgeOperationMode.Paused)
            {
                shouldBeActive = false;
                statusText = "Đang tạm dừng (Paused)";
            }
            else if (_hidReader.Status != DeviceConnectionStatus.Connected)
            {
                shouldBeActive = false;
                statusText = _hidReader.StatusMessage;
            }
            else if (_config.OperationMode == BridgeOperationMode.ForceOn)
            {
                chosenProfile = GetSelectedProfile();
                shouldBeActive = true;
                statusText = $"Đang hoạt động (Force On) — Profile: {chosenProfile.Name}";
            }
            else
            {
                // Auto-switch mode: match foreground process
                string? fg = _processWatcher.ForegroundProcess;
                if (!string.IsNullOrWhiteSpace(fg))
                {
                    string normalizedFg = Win32Window.NormalizeProcessName(fg);

                    // Prefer selected profile first if it matches current foreground app
                    var selected = GetSelectedProfile();
                    if (ProfileMatchesProcess(selected, normalizedFg))
                    {
                        chosenProfile = selected;
                    }
                    else
                    {
                        chosenProfile = _config.Profiles.FirstOrDefault(p => ProfileMatchesProcess(p, normalizedFg));
                    }
                }

                if (chosenProfile is not null)
                {
                    shouldBeActive = true;
                    statusText = $"Auto Active ({fg}.exe) — Profile: {chosenProfile.Name}";
                }
                else
                {
                    shouldBeActive = false;
                    statusText = string.IsNullOrWhiteSpace(fg)
                        ? "Auto (Chờ mở game mục tiêu)"
                        : $"Auto (Đang nghỉ trên {fg}.exe — chưa khớp profile nào)";
                }
            }

            bool profileSwitched = _effectiveProfile?.Id != chosenProfile?.Id;
            if ((!shouldBeActive && _isRemappingActive) || (shouldBeActive && profileSwitched))
            {
                _remapper.ReleaseAll();
            }

            _isRemappingActive = shouldBeActive;
            _effectiveProfile = chosenProfile;
            _runtimeStatusText = statusText;
        }

        StateChanged?.Invoke();
    }

    private static bool ProfileMatchesProcess(ControllerProfile profile, string normalizedFg)
    {
        return profile.TargetProcesses.Any(t =>
            string.Equals(Win32Window.NormalizeProcessName(t), normalizedFg, StringComparison.OrdinalIgnoreCase));
    }

    public void Dispose()
    {
        _remapper.ReleaseAll();
        _processWatcher.Dispose();
        _hidReader.Dispose();
    }
}
