using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace AppAvvio;

/// <summary>What to do with the window an app shows when the sequence opens it. Saved as a number: do not reorder.</summary>
public enum WindowAction { Keep = 0, Close = 1, Minimize = 2 }

/// <summary>
/// Closes (as its X would) or minimizes the window of an app opened by the sequence, for apps with no working
/// option to start in the notification area, such as the new Epic Games Launcher, which ignores "-silent".
/// It never terminates a process, and only touches windows that appeared after the launch.
/// </summary>
public sealed class LaunchedWindow
{
    /// <summary>How long to wait for the first window.</summary>
    public static readonly TimeSpan AppearLimit = TimeSpan.FromSeconds(60);
    // After the first window, others may follow (an updater, then the app itself).
    private static readonly TimeSpan FollowUp = TimeSpan.FromSeconds(10);
    // A window is touched only after staying visible this long: during startup some apps ignore the request.
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(250);

    private readonly HashSet<IntPtr> existing;
    private LaunchedWindow(HashSet<IntPtr> existing) => this.existing = existing;

    /// <summary>Call right before the launch: the windows already open are never touched.</summary>
    public static LaunchedWindow Prepare() => new([.. MainWindows().Select(x => x.Handle)]);

    /// <summary>Waits for the app's window and applies the action. Returns the level and text for the activity log. Takes ownership of <paramref name="process"/>.</summary>
    public async Task<(string Level, string Message)> ApplyAsync(Process? process, string path, WindowAction action, CancellationToken token, TimeSpan? appearLimit = null, TimeSpan? followUp = null)
    {
        // Keeping the Process open also keeps Windows from reusing its id while its children are looked up.
        using var owned = process;
        var family = new HashSet<int>();
        if (process != null) family.Add(process.Id);
        var folder = AppFolder(TargetPath(process, path));
        var firstSeen = new Dictionary<IntPtr, long>();
        var handled = new Dictionary<IntPtr, int>();
        var clock = Stopwatch.StartNew();
        long? firstAction = null;
        var refused = false;
        while (firstAction == null ? clock.Elapsed < (appearLimit ?? AppearLimit) : clock.ElapsedMilliseconds - firstAction < (followUp ?? FollowUp).TotalMilliseconds)
        {
            await Task.Delay(Poll, token);
            var windows = await Task.Run(() => { AddChildren(family); return MainWindows().Where(x => !existing.Contains(x.Handle) && !handled.ContainsKey(x.Handle) && Belongs(x.ProcessId, family, folder)).ToList(); }, token);
            foreach (var gone in firstSeen.Keys.Except(windows.Select(x => x.Handle)).ToList()) firstSeen.Remove(gone);
            foreach (var window in windows)
            {
                if (!firstSeen.TryGetValue(window.Handle, out var since)) { firstSeen[window.Handle] = clock.ElapsedMilliseconds; continue; }
                if (clock.ElapsedMilliseconds - since < Settle.TotalMilliseconds) continue;
                // Once per window: if the user opens it again from the notification area, it stays open.
                handled[window.Handle] = window.ProcessId;
                family.Add(window.ProcessId);
                refused |= !Act(window.Handle, action);
                firstAction ??= clock.ElapsedMilliseconds;
            }
        }
        if (firstAction == null) return ("RUN", "nessuna finestra comparsa");
        if (refused) return ("ERR", "Windows non permette di gestire la finestra (app aperta come amministratore?)");
        if (action == WindowAction.Minimize) return ("OK", "finestra ridotta a icona");
        if (!handled.Values.Any(IsAlive))
            return ("ERR", "chiudendo la finestra l’app si è chiusa del tutto: in Modifica scegli “Riducila a icona”");
        return handled.Keys.Any(IsWindowVisible) ? ("ERR", "la finestra è rimasta aperta") : ("OK", "finestra chiusa, l’app resta attiva");
    }

    private static bool Act(IntPtr window, WindowAction action) => action == WindowAction.Minimize
        ? ShowWindowAsync(window, SW_SHOWMINNOACTIVE)
        : PostMessage(window, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);

    private static bool Belongs(int processId, HashSet<int> family, string? folder) =>
        processId != Environment.ProcessId && (family.Contains(processId) || folder != null && IsInside(ProcessPath(processId), folder));

    /// <summary>
    /// The folder whose programs count as the app, since a launcher often hands over to another program next to
    /// it. Null for folders shared by unrelated programs (Windows, Desktop, Downloads…): there only the
    /// processes started by the app count.
    /// </summary>
    public static string? AppFolder(string? path)
    {
        if (string.IsNullOrEmpty(path) || !Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase)) return null;
        var folder = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(folder) || Path.GetPathRoot(folder) == folder) return null;
        if (IsInside(path, Environment.GetFolderPath(Environment.SpecialFolder.Windows))) return null;
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] shared =
        [
            profile, Path.Combine(profile, "Downloads"),
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
        ];
        return shared.Any(x => string.Equals(x, folder, StringComparison.OrdinalIgnoreCase)) ? null : folder;
    }

    public static bool IsInside(string? path, string folder) =>
        !string.IsNullOrEmpty(path) && folder.Length > 0 && path.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    // A shortcut does not say which program it opens: the started process does.
    private static string? TargetPath(Process? process, string path) =>
        Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase) || process == null ? path : ProcessPath(process.Id);

    /// <summary>True for a normal app window; false for splash screens, dialogs, tooltips and hidden windows.</summary>
    public static bool LooksLikeMainWindow(uint style, uint extendedStyle, bool owned, int width, int height) =>
        (style & WS_VISIBLE) != 0 && (style & (WS_THICKFRAME | WS_MINIMIZEBOX)) != 0 && (style & WS_MINIMIZE) == 0
        && (extendedStyle & (WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE)) == 0 && !owned && width >= 200 && height >= 150;

    private static List<(IntPtr Handle, int ProcessId)> MainWindows()
    {
        var result = new List<(IntPtr, int)>();
        EnumWindows((window, _) =>
        {
            if (GetWindowRect(window, out var r)
                && LooksLikeMainWindow((uint)GetWindowLong(window, GWL_STYLE), (uint)GetWindowLong(window, GWL_EXSTYLE), GetWindow(window, GW_OWNER) != IntPtr.Zero, r.Right - r.Left, r.Bottom - r.Top)
                && !(DwmGetWindowAttribute(window, DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0 && cloaked != 0))
            {
                GetWindowThreadProcessId(window, out var processId);
                result.Add((window, processId));
            }
            return true;
        }, IntPtr.Zero);
        return result;
    }

    // Adds the processes started by the known ones, also when those have already ended.
    private static void AddChildren(HashSet<int> family)
    {
        var snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (snapshot == new IntPtr(-1)) return;
        try
        {
            var parents = new List<(int Id, int Parent)>();
            var entry = new PROCESSENTRY32 { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32>() };
            for (var more = Process32First(snapshot, ref entry); more; more = Process32Next(snapshot, ref entry))
                parents.Add(((int)entry.th32ProcessID, (int)entry.th32ParentProcessID));
            bool added;
            do
            {
                added = false;
                foreach (var (id, parent) in parents) if (family.Contains(parent) && family.Add(id)) added = true;
            } while (added);
        }
        finally { CloseHandle(snapshot); }
    }

    private static string? ProcessPath(int processId)
    {
        var process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (process == IntPtr.Zero) return null;
        try
        {
            var text = new StringBuilder(1024);
            var length = text.Capacity;
            return QueryFullProcessImageName(process, 0, text, ref length) ? text.ToString() : null;
        }
        finally { CloseHandle(process); }
    }

    private static bool IsAlive(int processId)
    {
        try { using var process = Process.GetProcessById(processId); return !process.HasExited; }
        catch (ArgumentException) { return false; }
        catch (System.ComponentModel.Win32Exception) { return true; } // Running, but not readable from here.
    }

    private const uint WM_CLOSE = 0x0010, WS_VISIBLE = 0x10000000, WS_MINIMIZE = 0x20000000, WS_THICKFRAME = 0x00040000, WS_MINIMIZEBOX = 0x00020000,
        WS_EX_TOOLWINDOW = 0x00000080, WS_EX_NOACTIVATE = 0x08000000, GW_OWNER = 4, TH32CS_SNAPPROCESS = 2, PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const int SW_SHOWMINNOACTIVE = 7, GWL_STYLE = -16, GWL_EXSTYLE = -20, DWMWA_CLOAKED = 14;

    private delegate bool EnumWindowsCallback(IntPtr window, IntPtr parameter);
    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PROCESSENTRY32
    {
        public uint dwSize, cntUsage, th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID, cntThreads, th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
    }
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr parameter);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out RECT rectangle);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int processId);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll", EntryPoint = "PostMessageW", SetLastError = true)] private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr window, int command);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);
    [DllImport("kernel32.dll", EntryPoint = "Process32FirstW", CharSet = CharSet.Unicode)] private static extern bool Process32First(IntPtr snapshot, ref PROCESSENTRY32 entry);
    [DllImport("kernel32.dll", EntryPoint = "Process32NextW", CharSet = CharSet.Unicode)] private static extern bool Process32Next(IntPtr snapshot, ref PROCESSENTRY32 entry);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int processId);
    [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder text, ref int length);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
}
