using LkickBridge.Models;
using LkickBridge.Native;

namespace LkickBridge.Services;

public sealed class InputRemapper
{
    private readonly object _sync = new();

    // Tracks which logical controller buttons are currently contributing to a pressed virtual key
    private readonly Dictionary<ControllerButtonId, ushort> _activeButtonKeys = new();

    // Reference count per virtual key (handles multiple buttons mapped to the same key, e.g., Muse Dash Fever -> Space)
    private readonly Dictionary<ushort, int> _heldKeyRefCounts = new();

    // Lever tracking state
    private bool _hasLeverAnchor;
    private double _lastLeverNorm;
    private double _smoothedLeverNorm;
    private double _subPixelAccumulator;
    private double _lastAbsolutePercent = -1.0;

    public void ProcessSnapshot(HardwareSnapshot snapshot, ControllerProfile profile)
    {
        lock (_sync)
        {
            ProcessButtons(snapshot, profile);
            ProcessLever(snapshot, profile.Lever);
        }
    }

    public void ReleaseAll()
    {
        lock (_sync)
        {
            foreach (var kv in _heldKeyRefCounts)
            {
                if (kv.Value > 0)
                {
                    Win32Input.SendKey(kv.Key, isDown: false);
                }
            }

            _heldKeyRefCounts.Clear();
            _activeButtonKeys.Clear();
            ResetLeverTracking();
        }
    }

    public void ResetLeverTracking()
    {
        lock (_sync)
        {
            _hasLeverAnchor = false;
            _subPixelAccumulator = 0.0;
            _lastAbsolutePercent = -1.0;
        }
    }

    private void ProcessButtons(HardwareSnapshot snapshot, ControllerProfile profile)
    {
        foreach (var btnId in ControllerButtonMetadata.All)
        {
            bool isPressedNow = snapshot.PressedButtons.TryGetValue(btnId, out bool p) && p;
            ushort targetVk = profile.KeyBindings.TryGetValue(btnId, out ushort vk) ? vk : (ushort)0;

            bool wasActive = _activeButtonKeys.TryGetValue(btnId, out ushort activeVk);

            // If key binding changed while held, release old key first
            if (wasActive && (!isPressedNow || activeVk != targetVk))
            {
                _activeButtonKeys.Remove(btnId);
                DecrementAndReleaseKey(activeVk);
                wasActive = false;
            }

            if (isPressedNow && !wasActive && targetVk != 0)
            {
                _activeButtonKeys[btnId] = targetVk;
                IncrementAndPressKey(targetVk);
            }
        }
    }

    private void IncrementAndPressKey(ushort vk)
    {
        int count = _heldKeyRefCounts.TryGetValue(vk, out int current) ? current : 0;
        _heldKeyRefCounts[vk] = count + 1;
        if (count == 0)
        {
            Win32Input.SendKey(vk, isDown: true);
        }
    }

    private void DecrementAndReleaseKey(ushort vk)
    {
        if (!_heldKeyRefCounts.TryGetValue(vk, out int current))
        {
            return;
        }

        int next = Math.Max(0, current - 1);
        if (next == 0)
        {
            _heldKeyRefCounts.Remove(vk);
            Win32Input.SendKey(vk, isDown: false);
        }
        else
        {
            _heldKeyRefCounts[vk] = next;
        }
    }

    private void ProcessLever(HardwareSnapshot snapshot, LeverSettings lever)
    {
        if (lever.Mode == LeverOutputMode.Off)
        {
            _hasLeverAnchor = false;
            _subPixelAccumulator = 0.0;
            _lastAbsolutePercent = -1.0;
            return;
        }

        double currentNorm = lever.Invert
            ? (1.0 - snapshot.LeverNormalized)
            : snapshot.LeverNormalized;

        if (!_hasLeverAnchor)
        {
            _hasLeverAnchor = true;
            _lastLeverNorm = currentNorm;
            _smoothedLeverNorm = currentNorm;
            _subPixelAccumulator = 0.0;
            return;
        }

        // Optional exponential smoothing (0 = raw/instant, 0.85 = heavy smoothing)
        double alpha = Math.Clamp(1.0 - lever.Smoothing, 0.08, 1.0);
        _smoothedLeverNorm = _smoothedLeverNorm + alpha * (currentNorm - _smoothedLeverNorm);

        double deadzoneNorm = Math.Clamp(lever.DeadzonePercent, 0.0, 20.0) / 100.0;

        if (lever.Mode == LeverOutputMode.RelativeMouseX)
        {
            double delta = _smoothedLeverNorm - _lastLeverNorm;
            if (Math.Abs(delta) < deadzoneNorm)
            {
                return;
            }

            _lastLeverNorm = _smoothedLeverNorm;

            // Scale: sensitivity 1.0 => ~1000 px across full lever sweep
            double pixels = delta * 1000.0 * Math.Clamp(lever.Sensitivity, 0.1, 15.0);
            _subPixelAccumulator += pixels;

            int dx = (int)Math.Truncate(_subPixelAccumulator);
            if (dx != 0)
            {
                _subPixelAccumulator -= dx;
                Win32Input.SendMouseRelativeX(dx);
            }
        }
        else if (lever.Mode == LeverOutputMode.AbsoluteScreenX)
        {
            double minPct = Math.Clamp(lever.AbsoluteMinScreenPercent, 0.0, 100.0);
            double maxPct = Math.Clamp(lever.AbsoluteMaxScreenPercent, 0.0, 100.0);
            double targetPct = minPct + (_smoothedLeverNorm * (maxPct - minPct));

            if (_lastAbsolutePercent >= 0 && Math.Abs(targetPct - _lastAbsolutePercent) < Math.Max(0.05, lever.DeadzonePercent * 0.5))
            {
                return;
            }

            _lastAbsolutePercent = targetPct;
            Win32Input.SendMouseAbsolutePrimaryX(targetPct);
        }
    }
}
