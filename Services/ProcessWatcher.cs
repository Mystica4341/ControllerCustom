using LkickBridge.Native;

namespace LkickBridge.Services;

public sealed class ProcessWatcher : IDisposable
{
    private readonly Func<IReadOnlyList<string>> _getProtectedProcesses;
    private readonly System.Threading.Timer _timer;

    private string? _lastForegroundProcess;
    private bool _lastProtectedRunning;
    private string? _lastProtectedName;
    private int _isTicking;

    public string? ForegroundProcess => _lastForegroundProcess;
    public bool IsProtectedProcessRunning => _lastProtectedRunning;
    public string? MatchedProtectedProcess => _lastProtectedName;

    public event Action<string?>? ForegroundProcessChanged;
    public event Action<bool, string?>? ProtectedProcessStateChanged;

    public ProcessWatcher(Func<IReadOnlyList<string>> getProtectedProcesses)
    {
        _getProtectedProcesses = getProtectedProcesses;
        _timer = new System.Threading.Timer(OnTick, null, Timeout.Infinite, Timeout.Infinite);
    }

    public void Start()
    {
        _timer.Change(0, 250);
    }

    private void OnTick(object? state)
    {
        if (Interlocked.Exchange(ref _isTicking, 1) == 1)
        {
            return;
        }

        try
        {
            bool protectedNow = Win32Window.IsAnyProcessRunning(_getProtectedProcesses(), out string? protectedName);
            if (protectedNow != _lastProtectedRunning || !string.Equals(protectedName, _lastProtectedName, StringComparison.OrdinalIgnoreCase))
            {
                _lastProtectedRunning = protectedNow;
                _lastProtectedName = protectedName;
                ProtectedProcessStateChanged?.Invoke(protectedNow, protectedName);
            }

            string? fg = Win32Window.GetForegroundProcessName();
            if (!string.Equals(fg, _lastForegroundProcess, StringComparison.OrdinalIgnoreCase))
            {
                _lastForegroundProcess = fg;
                ForegroundProcessChanged?.Invoke(fg);
            }
        }
        catch
        {
        }
        finally
        {
            Interlocked.Exchange(ref _isTicking, 0);
        }
    }

    public void Dispose()
    {
        _timer.Dispose();
    }
}
