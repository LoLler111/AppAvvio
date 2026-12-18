using Microsoft.Win32;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;

namespace AppAvvio;

// Microsoft Store apps (Spotify, the new Teams, …) declare a StartupTask in their manifest instead of
// using the Run key. Windows keeps the per-user state in the registry; "disabled by user" (1) is the
// same value Task Manager writes, and apps cannot switch it back on by themselves.
public static class StoreStartup
{
    public const string Source = "App Store";
    public const string StateRoot = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\SystemAppData";
    private const string PackagesRoot = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";
    private const int DisabledByUser = 1, Enabled = 2, DisabledByPolicy = 3, EnabledByPolicy = 4;

    public sealed record ManifestTask(string PackageName, string DisplayName, string AppId, string TaskId, bool EnabledByDefault);

    /// <summary>
    /// Shown before a Store app moves into the sequence. Windows starts these apps at sign-in as a startup
    /// task, and many then stay hidden; AppAvvio can only open them as a normal launch (shell:AppsFolder),
    /// the same as the Start menu, and there is no public way to start them as a startup task.
    /// </summary>
    public const string SequenceWarning = "Attenzione: è un’app del Microsoft Store. Quando la avvia Windows all’accesso, l’app sa di partire in automatico e spesso resta nascosta. AppAvvio può aprirla solo come se la aprissi tu dal menu Start, quindi potrebbe mostrare la sua finestra a ogni accesso. Se succede, scegli Windows sulla sua riga per ridarle il suo avvio.";

    public static List<ManifestTask> ParseManifest(string xml)
    {
        var root = XDocument.Parse(xml).Root!;
        var identity = root.Elements().FirstOrDefault(x => x.Name.LocalName == "Identity");
        var packageName = (string?)identity?.Attribute("Name") ?? "";
        var packageDisplay = (string?)root.Elements().FirstOrDefault(x => x.Name.LocalName == "Properties")?.Elements().FirstOrDefault(x => x.Name.LocalName == "DisplayName") ?? "";
        return root.Descendants().Where(x => x.Name.LocalName == "StartupTask" && x.Attribute("TaskId") != null).Select(task =>
        {
            var app = task.Ancestors().FirstOrDefault(x => x.Name.LocalName == "Application");
            var display = (string?)task.Attribute("DisplayName") ?? "";
            return new ManifestTask(packageName, display.Length > 0 ? display : packageDisplay, (string?)app?.Attribute("Id") ?? "App",
                (string)task.Attribute("TaskId")!, !string.Equals((string?)task.Attribute("Enabled"), "false", StringComparison.OrdinalIgnoreCase));
        }).ToList();
    }

    /// <summary>Package family name from a full name: Name_Version_Architecture_ResourceId_PublisherId.</summary>
    public static string FamilyName(string fullName)
    {
        var parts = fullName.Split('_');
        return parts.Length >= 5 ? parts[0] + "_" + parts[^1] : fullName;
    }

    public static bool IsEnabledState(int? state, bool enabledByDefault) => state switch
    {
        Enabled or EnabledByPolicy => true,
        null => enabledByDefault,
        _ => false
    };

    public static StartupEntry CreateEntry(string fullName, ManifestTask task, int? state)
    {
        var family = FamilyName(fullName);
        return new StartupEntry
        {
            Name = FriendlyName(fullName, task),
            Source = Source,
            Location = family + "\\" + task.TaskId,
            Command = @"shell:AppsFolder\" + family + "!" + task.AppId,
            RegistryPath = StateRoot,
            ValueKind = state ?? -1, // Original state, -1 when Windows still uses the manifest default.
            IsEnabled = IsEnabledState(state, task.EnabledByDefault),
            ManualReason = state is DisabledByPolicy or EnabledByPolicy ? "gestita da policy" : ""
        };
    }

    public static List<StartupEntry> Read(List<string> warnings, bool includeDisabled = false)
    {
        var result = new List<StartupEntry>();
        using var packages = Registry.CurrentUser.OpenSubKey(PackagesRoot);
        if (packages == null) return result;
        foreach (var fullName in packages.GetSubKeyNames())
        {
            try
            {
                using var package = packages.OpenSubKey(fullName);
                if (package?.GetValue("PackageRootFolder") is not string folder) continue;
                var manifest = Path.Combine(folder, "AppxManifest.xml");
                if (!File.Exists(manifest)) continue;
                var text = File.ReadAllText(manifest);
                if (!text.Contains("windows.startupTask", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var task in ParseManifest(text))
                {
                    var entry = CreateEntry(fullName, task, ReadState(StateRoot, FamilyName(fullName), task.TaskId));
                    if ((entry.IsEnabled || includeDisabled) && !result.Any(x => x.Identity == entry.Identity)) result.Add(entry);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException or System.Security.SecurityException)
            { warnings.Add("App Store " + fullName + ": " + ex.Message); }
        }
        return result;
    }

    public static int? ReadState(string root, string family, string taskId)
    {
        using var key = Registry.CurrentUser.OpenSubKey(root + "\\" + family + "\\" + taskId);
        return key?.GetValue("State") is int state ? state : null;
    }
    private static (string Family, string TaskId) Split(StartupEntry entry)
    {
        var index = entry.Location.LastIndexOf('\\');
        if (index <= 0) throw new InvalidDataException("Voce App Store non valida.");
        return (entry.Location[..index], entry.Location[(index + 1)..]);
    }

    public static void Disable(StartupEntry entry, string root = StateRoot)
    {
        var (family, task) = Split(entry);
        if (ReadState(root, family, task) is DisabledByPolicy or EnabledByPolicy) throw new InvalidOperationException("Questa voce è gestita da policy.");
        using var key = Registry.CurrentUser.CreateSubKey(root + "\\" + family + "\\" + task);
        key.SetValue("State", DisabledByUser, RegistryValueKind.DWord);
    }

    public static void Restore(StartupEntry entry, string root = StateRoot)
    {
        var (family, task) = Split(entry);
        using var key = Registry.CurrentUser.CreateSubKey(root + "\\" + family + "\\" + task);
        if (entry.ValueKind == -1) key.DeleteValue("State", false); // Back to the app's own default.
        else key.SetValue("State", entry.ValueKind is Enabled ? Enabled : entry.ValueKind, RegistryValueKind.DWord);
    }

    /// <summary>Switches the task off again when its state no longer says "disabled". Returns true when something changed.</summary>
    public static bool Reapply(StartupEntry entry, string root = StateRoot)
    {
        var (family, task) = Split(entry);
        var state = ReadState(root, family, task);
        if (state is DisabledByUser or 0 or DisabledByPolicy or EnabledByPolicy) return false;
        using var key = Registry.CurrentUser.CreateSubKey(root + "\\" + family + "\\" + task);
        key.SetValue("State", DisabledByUser, RegistryValueKind.DWord);
        return true;
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int SHLoadIndirectString(string source, StringBuilder output, int size, IntPtr reserved);
    private static string FriendlyName(string fullName, ManifestTask task)
    {
        var name = task.DisplayName;
        if (name.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase))
        {
            var resource = name["ms-resource:".Length..];
            var uri = resource.StartsWith("//") ? "ms-resource:" + resource
                : resource.StartsWith('/') ? "ms-resource://" + task.PackageName + resource
                : "ms-resource://" + task.PackageName + "/Resources/" + resource;
            var output = new StringBuilder(512);
            try { name = SHLoadIndirectString("@{" + fullName + "?" + uri + "}", output, output.Capacity, IntPtr.Zero) == 0 ? output.ToString() : ""; }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { name = ""; }
        }
        if (name.Length > 0) return name;
        var package = task.PackageName;
        return package.Contains('.') ? package[(package.LastIndexOf('.') + 1)..] : package;
    }
}
