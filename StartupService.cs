using Microsoft.Win32;
using System.Diagnostics;
using System.IO;

namespace AppAvvio;

public static class StartupService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    // A logon task starts as soon as the user signs in. Run-key entries are instead launched by
    // Explorer after its startup delay, together with every other startup app, so the sequence
    // (and the apps at its top, e.g. Discord) would begin only after the others.
    public static bool IsRegistered() => RunValueExists() || ScheduledStartup.OwnTaskExists();
    /// <summary>How AppAvvio starts at sign-in, for the status panel: "task logon", "registro Run" or "".</summary>
    public static string Describe() => ScheduledStartup.OwnTaskExists() ? "task logon" : RunValueExists() ? "registro Run" : "";

    /// <summary>Returns true when AppAvvio uses the logon task, false when it fell back to the Run key.</summary>
    public static bool Register(bool enabled)
    {
        if (!enabled)
        {
            DeleteRunValue();
            ScheduledStartup.DeleteOwnTask();
            return false;
        }
        var path = Environment.ProcessPath!;
        try
        {
            ScheduledStartup.RegisterOwnTask(path, "--startup");
            DeleteRunValue();
            return true;
        }
        catch (Exception)
        {
            // Task Scheduler not available or not allowed: keep the classic registration.
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            key.SetValue("AppAvvio", $"\"{path}\" --startup");
            return false;
        }
    }

    /// <summary>Moves an existing registration to the logon task and refreshes its path, writing only when needed.</summary>
    public static void EnsureRegistered()
    {
        if (!IsRegistered()) return;
        if (!RunValueExists() && ScheduledStartup.OwnTaskMatches(Environment.ProcessPath!, "--startup")) return;
        Register(true);
    }

    private static bool RunValueExists()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue("AppAvvio") is string;
    }
    private static void DeleteRunValue()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, true);
        key?.DeleteValue("AppAvvio", false);
    }
    public static List<string> FindConflicts(IEnumerable<LaunchItem> items)
    {
        var managed = items.Where(x => x.Enabled).ToList();
        return StartupCatalog.Read()
            .Where(entry => managed.Any(item => item.OriginalStartup != null
                ? entry.Identity == item.OriginalStartup.Identity
                : item.Name.Length > 2 && entry.Name.Contains(item.Name, StringComparison.OrdinalIgnoreCase)))
            .Select(entry => entry.Name + " — " + entry.Description)
            .Distinct().ToList();
    }
    /// <summary>
    /// Apps such as Google Drive show their window instead of a tray icon when they start before the desktop
    /// is ready. That happens in two cases, and the apps are opened only once both are over:
    /// - the logon task starts AppAvvio before Explorer has created the taskbar (waited for at most
    ///   <see cref="TaskbarWaitLimit"/>);
    /// - after a restart Windows can sign in by itself and show the lock screen ("Use my sign-in info to
    ///   automatically finish setting up"): the logon task runs behind it, so the sequence waits for the
    ///   unlock, with no limit, as Windows does for the apps of its own startup.
    /// </summary>
    public static readonly TimeSpan TaskbarWaitLimit = TimeSpan.FromSeconds(90);
    // A short margin after the wait, while Explorer finishes preparing the notification area.
    private static readonly TimeSpan DesktopSettle = TimeSpan.FromSeconds(2);

    public static async Task RunAsync(IEnumerable<LaunchItem> items, CancellationToken token, Func<bool>? taskbarReady = null, Func<bool>? sessionLocked = null)
    {
        taskbarReady ??= TaskbarExists;
        sessionLocked ??= SessionLocked;
        var taskbarChecked = false;
        var sequence = Stopwatch.StartNew();
        foreach (var item in items) item.LaunchOffset = null;
        foreach (var item in items.Where(x => x.Enabled))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var timer = Stopwatch.StartNew();
                var delay = TimeSpan.FromSeconds(item.DelaySeconds);
                while (timer.Elapsed < delay)
                {
                    var remaining = delay - timer.Elapsed;
                    if (remaining <= TimeSpan.Zero) break;
                    item.Status = $"Tra {(int)Math.Ceiling(remaining.TotalSeconds)} s";
                    await Task.Delay(remaining < TimeSpan.FromSeconds(1) ? remaining : TimeSpan.FromSeconds(1), token);
                }
                token.ThrowIfCancellationRequested();
                var path = Environment.ExpandEnvironmentVariables(item.Path);
                if (!File.Exists(path)) { item.Status = "File non trovato"; continue; }
                // explorer.exe opens Store apps (shell:AppsFolder) and is always running, so it is not checked.
                if (System.IO.Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase) && !System.IO.Path.GetFileName(path).Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) && IsRunning(path))
                { item.Status = "Già in esecuzione"; continue; }
                if (!taskbarChecked)
                {
                    await WaitForDesktopAsync(item, taskbarReady, sessionLocked, token);
                    taskbarChecked = true;
                }
                using var process = Process.Start(new ProcessStartInfo(path, item.Arguments)
                { UseShellExecute = true, WorkingDirectory = string.IsNullOrWhiteSpace(item.WorkingDirectory) ? System.IO.Path.GetDirectoryName(path)! : Environment.ExpandEnvironmentVariables(item.WorkingDirectory) });
                item.LaunchOffset = sequence.Elapsed.TotalSeconds;
                item.Status = $"Avviata · {item.LaunchOffset:0.0} s";
            }
            catch (OperationCanceledException) { item.Status = "Annullato"; throw; }
            catch (Exception ex) { item.Status = "Errore: " + ex.Message; }
        }
    }
    private static async Task WaitForDesktopAsync(LaunchItem item, Func<bool> taskbarReady, Func<bool> sessionLocked, CancellationToken token)
    {
        var waited = false;
        if (sessionLocked())
        {
            waited = true;
            item.Status = "In attesa dello sblocco del PC";
            while (sessionLocked()) await Task.Delay(500, token);
        }
        if (!taskbarReady())
        {
            waited = true;
            var wait = Stopwatch.StartNew();
            item.Status = "In attesa della barra delle applicazioni";
            while (!taskbarReady() && wait.Elapsed < TaskbarWaitLimit) await Task.Delay(250, token);
        }
        if (waited) await Task.Delay(DesktopSettle, token);
    }
    private static bool TaskbarExists() => FindWindow("Shell_TrayWnd", null) != IntPtr.Zero;
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string? windowName);

    /// <summary>
    /// True only when Windows says the session is locked (WTSSessionInfoEx, SessionFlags = WTS_SESSIONSTATE_LOCK).
    /// When the state cannot be read the session counts as unlocked, so the sequence is never held back forever.
    /// </summary>
    private static bool SessionLocked()
    {
        const int WTSSessionInfoEx = 25, WTS_SESSIONSTATE_LOCK = 0;
        try
        {
            if (!WTSQuerySessionInformation(IntPtr.Zero, -1, WTSSessionInfoEx, out var buffer, out var bytes)) return false;
            try
            {
                // WTSINFOEXW: Level (DWORD), then WTSINFOEX_LEVEL1_W: SessionId, SessionState, SessionFlags.
                return bytes >= 16 && System.Runtime.InteropServices.Marshal.ReadInt32(buffer, 0) == 1
                    && System.Runtime.InteropServices.Marshal.ReadInt32(buffer, 12) == WTS_SESSIONSTATE_LOCK;
            }
            finally { WTSFreeMemory(buffer); }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return false; }
    }
    [System.Runtime.InteropServices.DllImport("wtsapi32.dll", EntryPoint = "WTSQuerySessionInformationW", SetLastError = true)]
    private static extern bool WTSQuerySessionInformation(IntPtr server, int sessionId, int infoClass, out IntPtr buffer, out int bytes);
    [System.Runtime.InteropServices.DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr memory);

    private static bool IsRunning(string path)
    {
        foreach (var process in Process.GetProcessesByName(System.IO.Path.GetFileNameWithoutExtension(path)))
        {
            using (process)
            {
                try { if (string.Equals(process.MainModule?.FileName, path, StringComparison.OrdinalIgnoreCase)) return true; }
                catch (System.ComponentModel.Win32Exception) { }
                catch (InvalidOperationException) { }
            }
        }
        return false;
    }
}

