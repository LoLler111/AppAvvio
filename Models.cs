using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.IO;

namespace AppAvvio;

public sealed class LaunchItem : INotifyPropertyChanged
{
    private string status = "Da avviare";
    private string health = "Da verificare";
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public string Arguments { get; set; } = "";
    public string WorkingDirectory { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public int DelaySeconds { get; set; }
    /// <summary>What to do with the window the app shows when the sequence opens it.</summary>
    public WindowAction AfterLaunch { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string DelayLabel => DelaySeconds == 0 ? "Subito" : DelaySeconds % 60 == 0 ? $"Dopo {DelaySeconds / 60} min" : $"Dopo {DelaySeconds} s";
    [System.Text.Json.Serialization.JsonIgnore]
    public string HealthLabel => !Enabled ? "In pausa" : Health == "Configurazione OK" ? "Pronta" : Health == "Da verificare" ? "Da controllare" : "Da controllare · " + Health;
    public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    [System.Text.Json.Serialization.JsonIgnore]
    public System.Windows.Media.ImageSource? Icon => AppIcons.Get(Path);
    [System.Text.Json.Serialization.JsonIgnore]
    public int Order { get; set; }
    public StartupEntry? OriginalStartup { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string Status { get => status; set { status = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Status))); PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StatusColor))); PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(StatusLine))); } }
    // Technical details shown by the redesigned window.
    [System.Text.Json.Serialization.JsonIgnore]
    public string StatusColor => Status.StartsWith("Avviata") || Status == "Avvio richiesto" ? "#FDCB38"
        : Status == "File non trovato" || Status.StartsWith("Errore") ? "#FF8466"
        : Status.StartsWith("Tra ") || Status == "Già in esecuzione" ? "#60A5FA" : "#8FA6B8";
    [System.Text.Json.Serialization.JsonIgnore]
    public string StatusLine => Status.StartsWith("Avviata") || Status == "Avvio richiesto" ? "#7A6420"
        : Status == "File non trovato" || Status.StartsWith("Errore") ? "#6B3326"
        : Status.StartsWith("Tra ") || Status == "Già in esecuzione" ? "#24456B" : "#1D4059";
    [System.Text.Json.Serialization.JsonIgnore]
    public string CommandLine => (Path.Contains(' ') ? "\"" + Path + "\"" : Path) + (Arguments.Length > 0 ? " " + Arguments : "");
    [System.Text.Json.Serialization.JsonIgnore]
    public string OriginLabel => OriginalStartup == null ? "aggiunta a mano" : OriginalStartup.OriginShort;
    [System.Text.Json.Serialization.JsonIgnore]
    public string Initial => Name.Length > 0 ? Name[..1].ToUpperInvariant() : "?";
    /// <summary>Seconds from the start of the sequence, given the waits of the apps before it.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int PlannedOffset { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string PlannedLabel => "T+" + (PlannedOffset < 60 ? PlannedOffset + "s" : PlannedOffset % 60 == 0 ? PlannedOffset / 60 + "min" : $"{PlannedOffset / 60}m{PlannedOffset % 60:00}s");
    [System.Text.Json.Serialization.JsonIgnore]
    public string WaitLabel => DelaySeconds == 0 ? "+0 s" : DelaySeconds % 60 == 0 ? $"+{DelaySeconds / 60} min" : $"+{DelaySeconds} s";
    /// <summary>Seconds after the start of the last run at which the app was opened.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public double? LaunchOffset { get; set; }
    public event PropertyChangedEventHandler? PropertyChanged;
    [System.Text.Json.Serialization.JsonIgnore]
    public string Health { get => health; set { health = value; Refresh(); } }
}

public sealed class Configuration
{
    public bool QuietStartup { get; set; } = true;
    public List<LaunchItem> Items { get; set; } = [];
    public List<StartupEntry> DisabledStartup { get; set; } = [];
    public string Repository { get; set; } = "";
    /// <summary>Re-apply the user's choices at every sign-in when an app re-adds its own startup.</summary>
    public bool EnforceRules { get; set; } = true;
    public List<StartupCorrection> Corrections { get; set; } = [];
    /// <summary>Startup entries already seen, to point out new ones. Null until the first scan.</summary>
    public List<string>? KnownStartup { get; set; }
    public List<ActivityEntry> Activity { get; set; } = [];
    public LastRunInfo? LastRun { get; set; }
}

/// <summary>One line of the rules monitor: RUN, OK, FIX, NEW, SET or ERR.</summary>
public sealed class ActivityEntry
{
    public DateTime When { get; set; }
    public string Level { get; set; } = "";
    public string Message { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore] public string Time => When.Date == DateTime.Today ? When.ToString("HH:mm:ss") : When.ToString("dd'/'MM HH:mm");
    [System.Text.Json.Serialization.JsonIgnore] public string LevelColor => Level switch { "FIX" or "NEW" => "#FF8466", "ERR" => "#FF8466", "OK" => "#FDCB38", "SET" => "#B3C3D0", _ => "#60A5FA" };
}

public sealed class LastRunInfo
{
    public DateTime Started { get; set; }
    public double Seconds { get; set; }
    public int Errors { get; set; }
    public bool Interrupted { get; set; }
    public List<RunMark> Marks { get; set; } = [];
}

public sealed class RunMark
{
    public string Name { get; set; } = "";
    public double Offset { get; set; }
    public bool Ok { get; set; }
}

public sealed class StartupCorrection
{
    public DateTime When { get; set; }
    public string Name { get; set; } = "";
    public string Detail { get; set; } = "";
    public override string ToString() => $"{When:dd'/'MM HH:mm} · {Name} · {Detail}";
    [System.Text.Json.Serialization.JsonIgnore] public string Time => When.ToString("dd'/'MM HH:mm");
}

public static class SettingsStore
{
    public static string Folder => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AppAvvio", "Data");
    public static string FilePath => System.IO.Path.Combine(Folder, "settings.json");
    public static Configuration Load(string? filePath = null)
    {
        var path = filePath ?? FilePath;
        var config = File.Exists(path) ? JsonSerializer.Deserialize<Configuration>(File.ReadAllText(path)) ?? throw new InvalidDataException("Configurazione vuota.") : new();
        Validate(config);
        config.Corrections ??= [];
        config.Activity ??= [];
        return config;
    }
    private static void Validate(Configuration config)
    {
        if (config.Items == null || config.DisabledStartup == null || config.Items.Any(x => x == null || string.IsNullOrWhiteSpace(x.Name) || string.IsNullOrWhiteSpace(x.Path) || x.Arguments == null || x.WorkingDirectory == null || x.DelaySeconds < 0 || x.DelaySeconds > 86400))
            throw new InvalidDataException("Una delle app contiene dati incompleti o un’attesa non valida.");
    }
    public static void Save(Configuration config, string? filePath = null)
    {
        Validate(config);
        var path = System.IO.Path.GetFullPath(filePath ?? FilePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true }));
        if (File.Exists(path)) File.Copy(path, path + ".bak", true);
        File.Move(temporary, path, true);
    }
}
