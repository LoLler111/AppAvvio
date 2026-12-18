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
    /// The logon task starts AppAvvio before Explorer has created the taskbar. An app opened then, such as
    /// Google Drive, finds no notification area for its tray icon and shows its window instead: so the
    /// apps are opened only once the taskbar exists (or after <see cref="TaskbarWaitLimit"/> anyway).
    /// </summary>
    public static readonly TimeSpan TaskbarWaitLimit = TimeSpan.FromSeconds(90);
    // A short margin after the taskbar appears, while Explorer creates the notification area.
    private static readonly TimeSpan TaskbarSettle = TimeSpan.FromSeconds(2);

    public static async Task RunAsync(IEnumerable<LaunchItem> items, CancellationToken token, Func<bool>? taskbarReady = null)
    {
        taskbarReady ??= TaskbarExists;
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
                    await WaitForTaskbarAsync(item, taskbarReady, token);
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
    private static async Task WaitForTaskbarAsync(LaunchItem item, Func<bool> taskbarReady, CancellationToken token)
    {
        if (taskbarReady()) return;
        var wait = Stopwatch.StartNew();
        item.Status = "In attesa della barra delle applicazioni";
        while (!taskbarReady() && wait.Elapsed < TaskbarWaitLimit) await Task.Delay(250, token);
        if (wait.Elapsed < TaskbarWaitLimit) await Task.Delay(TaskbarSettle, token);
    }
    private static bool TaskbarExists() => FindWindow("Shell_TrayWnd", null) != IntPtr.Zero;
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string? windowName);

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

