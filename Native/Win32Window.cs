using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace LkickBridge.Native;

public static class Win32Window
{
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    public static string? GetForegroundProcessName()
    {
        IntPtr hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
        {
            return null;
        }

        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0)
        {
            return null;
        }

        // Works even when target game runs elevated (Admin)
        IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (hProc != IntPtr.Zero)
        {
            try
            {
                var sb = new StringBuilder(512);
                int len = sb.Capacity;
                if (QueryFullProcessImageName(hProc, 0, sb, ref len))
                {
                    return Path.GetFileNameWithoutExtension(sb.ToString());
                }
            }
            finally
            {
                CloseHandle(hProc);
            }
        }

        try
        {
            using var proc = Process.GetProcessById((int)pid);
            return proc.ProcessName;
        }
        catch
        {
            return null;
        }
    }

    public static bool IsAnyProcessRunning(IEnumerable<string> processNames, out string? matchedName)
    {
        matchedName = null;
        var targets = new HashSet<string>(
            processNames
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Select(NormalizeProcessName),
            StringComparer.OrdinalIgnoreCase);

        if (targets.Count == 0)
        {
            return false;
        }

        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                if (targets.Contains(proc.ProcessName))
                {
                    matchedName = proc.ProcessName;
                    return true;
                }
            }
            catch
            {
                // Ignore inaccessible system processes
            }
            finally
            {
                proc.Dispose();
            }
        }

        return false;
    }

    public static List<string> GetRunningWindowedProcesses()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var currentPid = Environment.ProcessId;

        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                if (proc.Id != currentPid && proc.MainWindowHandle != IntPtr.Zero && !string.IsNullOrWhiteSpace(proc.ProcessName))
                {
                    names.Add(proc.ProcessName);
                }
            }
            catch
            {
            }
            finally
            {
                proc.Dispose();
            }
        }

        return names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static string NormalizeProcessName(string raw)
    {
        string trimmed = raw.Trim();
        if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^4];
        }
        return trimmed;
    }

    public static bool IsRunningAsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }
}
