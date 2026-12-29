using AppAvvio;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// The test program opened again as an app with a window: "exit" ends when its window is closed, "tray" hides it and stays.
if (args.Length == 2 && args[0] == "--window-fixture")
{
    var fixture = new Thread(() =>
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var window = new Window { Title = "AppAvvio fixture", Width = 400, Height = 300, ShowActivated = false };
        window.Closing += (_, e) => { if (args[1] == "tray") { e.Cancel = true; window.Hide(); } else app.Shutdown(); };
        var limit = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(40) }; // Never left behind.
        limit.Tick += (_, _) => Environment.Exit(0);
        limit.Start();
        window.Show();
        app.Run();
    });
    fixture.SetApartmentState(ApartmentState.STA);
    fixture.Start();
    fixture.Join();
    return;
}

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
    Console.WriteLine("PASS: " + message);
}

var first = new LaunchItem { Path = @"C:\missing-appavvio-test\first.exe" };
var second = new LaunchItem { Path = @"C:\missing-appavvio-test\second.exe" };
var disabled = new LaunchItem { Enabled = false, Path = first.Path };
await StartupService.RunAsync([first, disabled, second], CancellationToken.None);
Check(first.Status == "File non trovato" && second.Status == "File non trovato", "Un file mancante non blocca le app successive");
Check(disabled.Status == "Da avviare", "Le app disabilitate sono saltate");
var waiting = new LaunchItem { Path = first.Path, DelaySeconds = 60 };
var later = new LaunchItem { Path = second.Path };
using var cancellation = new CancellationTokenSource(100);
try
{
    await StartupService.RunAsync([waiting, later], cancellation.Token);
    throw new Exception("La cancellazione non è stata propagata");
}
catch (OperationCanceledException) { }
Check(waiting.Status == "Annullato", "L'attesa può essere annullata");
Check(later.Status == "Da avviare", "Dopo l'interruzione non vengono avviate altre app");

var countdown = new LaunchItem { Path = first.Path, DelaySeconds = 2 };
var observed = new List<string>();
countdown.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(LaunchItem.Status)) observed.Add(countdown.Status); };
await StartupService.RunAsync([countdown], CancellationToken.None);
Check(observed.Contains("Tra 2 s") && observed.Contains("Tra 1 s") && countdown.Status == "File non trovato", "Il conto alla rovescia si aggiorna e termina anche con un file mancante");
var whoami = Path.Combine(Environment.SystemDirectory, "whoami.exe");
if (File.Exists(whoami))
{
    var checks = 0;
    var early = new LaunchItem { Path = whoami };
    var taskbarStatuses = new List<string>();
    early.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(LaunchItem.Status)) taskbarStatuses.Add(early.Status); };
    await StartupService.RunAsync([early], CancellationToken.None, () => ++checks > 3, () => false);
    Check(checks > 3 && taskbarStatuses.Contains("In attesa della barra delle applicazioni") && early.Status.StartsWith("Avviata"), "All’accesso le app aspettano la barra delle applicazioni (icone nell’area di notifica)");
    // Another program: the whoami opened above may still be running and would be skipped.
    var blocked = new LaunchItem { Path = Path.Combine(Environment.SystemDirectory, "hostname.exe") };
    using var taskbarCancel = new CancellationTokenSource(300);
    try { await StartupService.RunAsync([blocked], taskbarCancel.Token, () => false, () => false); throw new Exception("Attesa della barra non annullata: " + blocked.Status); }
    catch (OperationCanceledException) { }
    Check(blocked.Status == "Annullato", "L’attesa della barra delle applicazioni può essere annullata");
}
if (File.Exists(whoami))
{
    // After a restart Windows may sign in by itself behind the lock screen: the apps wait for the unlock.
    var lockChecks = 0;
    var locked = new LaunchItem { Path = Path.Combine(Environment.SystemDirectory, "whoami.exe") };
    var lockStatuses = new List<string>();
    locked.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(LaunchItem.Status)) lockStatuses.Add(locked.Status); };
    await Task.Delay(1000); // The whoami opened above must have ended, or it would be skipped as already running.
    var lockLog = new List<string>();
    await StartupService.RunAsync([locked], CancellationToken.None, () => true, () => ++lockChecks <= 3, lockLog.Add);
    Check(lockChecks > 3 && lockStatuses.Contains("In attesa dello sblocco del PC") && locked.Status.StartsWith("Avviata"), "Con il PC bloccato dopo un riavvio le app aspettano lo sblocco");
    Check(lockLog.Count == 2 && lockLog[0].StartsWith("controllo prima delle app · sessione ") && lockLog[0].Contains(" · desktop ") && lockLog[0].Contains(" · barra ")
        && lockLog[1].StartsWith("attesa sblocco del PC") && lockLog[1].Contains("stato della sessione"), "Il registro annota cosa ha visto AppAvvio e quanto ha aspettato lo sblocco");
}
const uint visible = 0x10000000, resizable = 0x00040000, minimizeBox = 0x00020000, minimized = 0x20000000, toolWindow = 0x80;
Check(LaunchedWindow.LooksLikeMainWindow(visible | resizable, 0, false, 1200, 800) && LaunchedWindow.LooksLikeMainWindow(visible | minimizeBox, 0, false, 400, 300), "La finestra principale di un’app viene riconosciuta");
Check(!LaunchedWindow.LooksLikeMainWindow(visible, 0, false, 600, 400) && !LaunchedWindow.LooksLikeMainWindow(resizable, 0, false, 600, 400) && !LaunchedWindow.LooksLikeMainWindow(visible | resizable, 0, true, 600, 400)
    && !LaunchedWindow.LooksLikeMainWindow(visible | resizable, toolWindow, false, 600, 400) && !LaunchedWindow.LooksLikeMainWindow(visible | resizable | minimized, 0, false, 600, 400) && !LaunchedWindow.LooksLikeMainWindow(visible | resizable, 0, false, 100, 40), "Schermate di caricamento, finestre nascoste, di dialogo o già ridotte non vengono toccate");
Check(LaunchedWindow.AppFolder(@"C:\Users\Test\AppData\Local\Epic Games\Launcher\EpicGamesLauncher.exe") == @"C:\Users\Test\AppData\Local\Epic Games\Launcher"
    && LaunchedWindow.AppFolder(Path.Combine(Environment.SystemDirectory, "cmd.exe")) == null && LaunchedWindow.AppFolder(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "app.exe")) == null, "Le cartelle condivise da più programmi non identificano un’app");
Check(LaunchedWindow.IsInside(@"C:\App\bin\ui.exe", @"C:\App") && !LaunchedWindow.IsInside(@"C:\App2\ui.exe", @"C:\App") && !LaunchedWindow.IsInside(null, @"C:\App"), "Il confronto delle cartelle non confonde nomi simili");
{
    var self = Environment.ProcessPath!;
    System.Diagnostics.Process Fixture(string mode) => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(self) { ArgumentList = { "--window-fixture", mode }, UseShellExecute = false })!;
    void End(System.Diagnostics.Process process) { try { process.Kill(); } catch (InvalidOperationException) { } process.Dispose(); }
    async Task<(string Level, string Message, bool Alive)> Handle(string mode, WindowAction action)
    {
        var prepared = LaunchedWindow.Prepare();
        var process = Fixture(mode);
        using var observer = System.Diagnostics.Process.GetProcessById(process.Id);
        try
        {
            var (level, message) = await prepared.ApplyAsync(process, self, action, CancellationToken.None, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(3));
            return (level, message, !observer.HasExited);
        }
        finally { try { observer.Kill(); } catch (InvalidOperationException) { } }
    }
    var other = Fixture("exit");
    try
    {
        for (var i = 0; i < 100 && other.MainWindowHandle == IntPtr.Zero; i++) { await Task.Delay(200); other.Refresh(); }
        Check(other.MainWindowHandle != IntPtr.Zero, "La finestra di prova si apre");
        await Task.Delay(500);
        var tray = await Handle("tray", WindowAction.Close);
        Check(tray is { Level: "OK", Alive: true }, "Chiudere la finestra lascia attiva un’app dell’area di notifica: " + tray.Message);
        var exit = await Handle("exit", WindowAction.Close);
        Check(exit is { Level: "ERR", Alive: false } && exit.Message.Contains("Riducila a icona"), "Un’app che termina con la X viene segnalata: " + exit.Message);
        var minimize = await Handle("exit", WindowAction.Minimize);
        Check(minimize is { Level: "OK", Alive: true }, "Ridurre a icona non chiude l’app: " + minimize.Message);
        Check(!other.HasExited, "Le finestre già aperte dello stesso programma non vengono toccate");
    }
    finally { End(other); }

    // Through the sequence, with a launcher that opens another program and ends.
    var scriptFolder = Path.Combine(Path.GetTempPath(), "AppAvvioWindowTest-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(scriptFolder);
    try
    {
        var script = Path.Combine(scriptFolder, "launcher.cmd");
        File.WriteAllText(script, "@start \"\" \"" + self + "\" --window-fixture exit\r\n");
        var outcome = new TaskCompletionSource<(string Level, string Message)>();
        var launcher = new LaunchItem { Name = "Launcher", Path = script, AfterLaunch = WindowAction.Close };
        using (var source = new CancellationTokenSource())
            await StartupService.RunAsync([launcher], source.Token, () => true, () => false, windowLog: (level, message) => outcome.TrySetResult((level, message)));
        Check(launcher.Status.StartsWith("Avviata") && !outcome.Task.IsCompleted, "La sequenza non aspetta la finestra dell’app");
        var result = await outcome.Task.WaitAsync(TimeSpan.FromSeconds(90));
        Check(result.Message.StartsWith("Launcher · chiudendo la finestra"), "La finestra viene trovata anche se il launcher passa a un altro programma: " + result.Message);
    }
    finally { Directory.Delete(scriptFolder, true); }
}
// WTSINFOEXW as Windows returns it for a session in use (SessionState WTSActive = 0) and unlocked or locked.
static byte[] SessionInfo(int flags)
{
    var data = new byte[24];
    BitConverter.GetBytes(1).CopyTo(data, 0);     // Level
    BitConverter.GetBytes(3).CopyTo(data, 8);     // SessionId
    BitConverter.GetBytes(0).CopyTo(data, 12);    // SessionState: WTSActive
    BitConverter.GetBytes(flags).CopyTo(data, 16); // SessionFlags
    return data;
}
Check(!StartupService.IsLockedSessionInfo(SessionInfo(1)), "Un PC sbloccato e in uso non risulta bloccato (la sequenza non resta ferma)");
Check(StartupService.IsLockedSessionInfo(SessionInfo(0)), "Un PC bloccato risulta bloccato");
Check(!StartupService.IsLockedSessionInfo(SessionInfo(-1)) && !StartupService.IsLockedSessionInfo([]), "Uno stato sconosciuto non blocca la sequenza");
Check(StartupService.ReadSessionFlags(SessionInfo(1)) == 1 && StartupService.ReadSessionFlags([]) == null, "Lo stato grezzo della sessione è leggibile per il registro");
Console.WriteLine("INFO: " + StartupService.DescribeDesktop());
var storageFolder = Path.Combine(Path.GetTempPath(), "AppAvvioUxTest-" + Guid.NewGuid().ToString("N"));
var storagePath = Path.Combine(storageFolder, "settings.json");
try
{
    var config = new Configuration { QuietStartup = false, Items = [new LaunchItem { Name = "Test", Path = first.Path, DelaySeconds = 30, AfterLaunch = WindowAction.Close }] };
    SettingsStore.Save(config, storagePath);
    config.Items[0].DelaySeconds = 60;
    SettingsStore.Save(config, storagePath);
    Check(SettingsStore.Load(storagePath).Items[0].DelaySeconds == 60 && !SettingsStore.Load(storagePath).QuietStartup, "Attesa e preferenza di avvio discreto persistono dopo la riapertura");
    Check(SettingsStore.Load(storagePath).Items[0].AfterLaunch == WindowAction.Close && System.Text.Json.JsonSerializer.Deserialize<LaunchItem>("""{"Name":"A","Path":"B"}""")!.AfterLaunch == WindowAction.Keep, "La scelta per la finestra persiste e le app già salvate la lasciano aperta");
    Check(SettingsStore.Load(storagePath + ".bak").Items[0].DelaySeconds == 30, "Il salvataggio mantiene una copia della configurazione precedente");
    config.Items[0].DelaySeconds = -1;
    try { SettingsStore.Save(config, storagePath); throw new Exception("Attesa negativa salvata"); } catch (InvalidDataException) { }
    Check(SettingsStore.Load(storagePath).Items[0].DelaySeconds == 60, "Una modifica non valida non sovrascrive i dati salvati");
    File.WriteAllText(storagePath, "{broken");
    try { SettingsStore.Load(storagePath); throw new Exception("Configurazione corrotta accettata"); } catch (System.Text.Json.JsonException) { }
    Check(SettingsStore.Load(storagePath + ".bak").Items.Count == 1, "La lettura di dati corrotti conserva il backup");
}
finally { foreach (var file in Directory.EnumerateFiles(storageFolder)) File.Delete(file); Directory.Delete(storageFolder); }

var parsedCommand = StartupCatalog.ParseCommand("\"C:\\Users\\Test\\Discord\\Update.exe\" --processStart Discord.exe");
Check(parsedCommand.Path.EndsWith("Update.exe") && parsedCommand.Arguments == "--processStart Discord.exe", "Il launcher di Discord mantiene gli argomenti originali");
var testKey = @"Software\AppAvvioTests\" + Guid.NewGuid().ToString("N");
try
{
    var original = new StartupEntry { Name = "Test", Command = "\"%LOCALAPPDATA%\\Discord\\Update.exe\" --processStart Discord.exe", Source = "Registro utente", ValueKind = (int)Microsoft.Win32.RegistryValueKind.ExpandString };
    using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(testKey)) key.SetValue(original.Name, original.Command, Microsoft.Win32.RegistryValueKind.ExpandString);
    StartupCatalog.Disable(original, testKey);
    using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(testKey)) Check(key!.GetValue(original.Name) == null, "La presa in gestione disattiva la voce originale");
    StartupCatalog.Restore(original, testKey);
    using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(testKey)) Check(Equals(key!.GetValue(original.Name, null, Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames), original.Command) && key.GetValueKind(original.Name) == Microsoft.Win32.RegistryValueKind.ExpandString, "Ripristino esatto del comando e del tipo di registro");
    using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(testKey, true)) key!.SetValue(original.Name, "Changed");
    try { StartupCatalog.Disable(original, testKey); throw new Exception("Modifica concorrente ignorata"); } catch (IOException) { }
    try { StartupCatalog.Restore(original, testKey); throw new Exception("Voce diversa sovrascritta"); } catch (IOException) { }
    Check(true, "Le modifiche concorrenti non vengono cancellate o sovrascritte");
}
finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(testKey, false); }

var fixtureSid = System.Security.Principal.WindowsIdentity.GetCurrent().User!.Value;
var taskXml = $"""
<Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
 <Triggers><LogonTrigger><Enabled>true</Enabled><UserId>{fixtureSid}</UserId></LogonTrigger></Triggers>
 <Principals><Principal id="Author"><UserId>{fixtureSid}</UserId><LogonType>InteractiveToken</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>
 <Settings><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><ExecutionTimeLimit>PT0S</ExecutionTimeLimit><Enabled>true</Enabled></Settings>
 <Actions Context="Author"><Exec><Command>C:\Windows\System32\notepad.exe</Command><Arguments>test.txt</Arguments><WorkingDirectory>C:\Windows</WorkingDirectory></Exec></Actions>
</Task>
""";
var scheduled = ScheduledStartup.Parse("Test", @"\AppAvvioTests\Test", taskXml, fixtureSid)!;
Check(scheduled.CanManage && scheduled.WorkingDirectory == @"C:\Windows" && scheduled.Command.Contains("test.txt"), "Attività utente importabile con argomenti e cartella di lavoro");
Check(!ScheduledStartup.Parse("Test", @"\Test", taskXml.Replace("LeastPrivilege", "HighestAvailable"), fixtureSid)!.CanManage, "Attività elevate non convertite in avvii ordinari");
Check(!ScheduledStartup.Parse("Test", @"\Test", taskXml.Replace("LogonTrigger", "BootTrigger"), fixtureSid)!.CanManage, "Attività prima del login solo consultabili");
Check(ScheduledStartup.Parse("Test", @"\Test", taskXml.Replace("LogonTrigger", "TimeTrigger"), fixtureSid) == null, "Le attività senza avvio o accesso sono escluse");
Check(!ScheduledStartup.Parse("Test", @"\Microsoft\Test", taskXml, fixtureSid)!.CanManage, "Attività di Windows solo consultabili");
Check(ScheduledStartup.SameDefinition(taskXml, taskXml.Replace("<Enabled>true</Enabled></Settings>", "<Enabled>false</Enabled></Settings>")), "Il confronto XML consente il ripristino di una attività disabilitata");
Check(!ScheduledStartup.SameDefinition(taskXml, taskXml.Replace("test.txt", "changed.txt")), "Una attività aggiornata non viene sovrascritta");
var ownTaskXml = ScheduledStartup.BuildOwnTaskXml(@"C:\Users\Test\AppData\Local\AppAvvio\current\AppAvvio.exe", "--startup", fixtureSid);
Check(ScheduledStartup.SameOwnTask(ownTaskXml, @"C:\Users\Test\AppData\Local\AppAvvio\current\AppAvvio.exe", "--startup"), "L’attività di accesso di AppAvvio punta all’eseguibile con --startup");
Check(!ScheduledStartup.SameOwnTask(ownTaskXml, @"C:\Altro\AppAvvio.exe", "--startup"), "Un percorso cambiato dopo lo spostamento viene riscritto");
Check(!ScheduledStartup.SameOwnTask(ownTaskXml.Replace("<Priority>4</Priority>", "<Priority>7</Priority>"), @"C:\Users\Test\AppData\Local\AppAvvio\current\AppAvvio.exe", "--startup"), "La priorità ridotta predefinita non viene ereditata dalle app avviate");
Check(ownTaskXml.Contains("<LogonTrigger>") && !ownTaskXml.Contains("<Delay>") && ownTaskXml.Contains("<ExecutionTimeLimit>PT0S</ExecutionTimeLimit>"), "L’attività parte all’accesso senza ritardo né limite di durata");
var registryEntry = new StartupEntry { Name = "32bit", Source = "Registro utente", RegistryViewId = 512 };
Check(registryEntry.Description.Contains("32 bit"), "Origine registro 32 bit visibile");

var auditOriginal = new StartupEntry { Name = "Chat", Source = "Registro utente", Command = "\"C:\\Chat\\Update.exe\" --start Chat.exe" };
var auditItem = new LaunchItem { Name = "Chat", Path = @"C:\Chat\Update.exe", Arguments = "--start Chat.exe", OriginalStartup = auditOriginal };
Check(SequenceAudit.Check(auditItem, [], false, _ => true) == "Configurazione OK", "Voce rimossa da Windows e sequenza presente sono una configurazione valida");
Check(SequenceAudit.Check(auditItem, [auditOriginal], false, _ => true).Contains("riattivato"), "Rilevato ritorno dell'avvio originale");
var changedOriginal = new StartupEntry { Name = "Chat", Source = "Registro utente", Command = "\"C:\\Chat\\New.exe\"" };
Check(SequenceAudit.Check(auditItem, [changedOriginal], false, _ => true).Contains("comando modificato"), "Rilevato comando cambiato dopo un aggiornamento");
var otherSource = new StartupEntry { Name = "NewChatLauncher", Source = "Task Scheduler", Command = auditOriginal.Command, Location = @"\NewChat" };
Check(SequenceAudit.Check(auditItem, [otherSource], false, _ => true).Contains("Possibile altro avvio"), "Rilevato avvio equivalente in una origine differente");
otherSource.IsEnabled = false;
Check(SequenceAudit.Check(auditItem, [otherSource], false, _ => true) == "Configurazione OK", "Gli avvii disabilitati non sono segnalati come conflitti");
Check(SequenceAudit.Check(auditItem, [], false, _ => false).Contains("File non trovato"), "Percorso della sequenza mancante segnalato");
Check(SequenceAudit.Check(auditItem, [], true, _ => true).Contains("parziale"), "Una scansione incompleta non viene dichiarata valida");
var taskItem = new LaunchItem { Name = scheduled.Name, Path = @"C:\Windows\System32\notepad.exe", OriginalStartup = scheduled };
var disabledScheduled = ScheduledStartup.Parse(scheduled.Name, scheduled.Location, scheduled.TaskXml, fixtureSid)!;
disabledScheduled.IsEnabled = false;
Check(SequenceAudit.Check(taskItem, [disabledScheduled], false, _ => true) == "Configurazione OK", "Attività originale disabilitata e invariata è attesa");
Check(SequenceAudit.Check(taskItem, [], false, _ => true).Contains("Attività originale non trovata"), "Attività di backup eliminata viene segnalata");
Check(auditItem.Path == @"C:\Chat\Update.exe" && auditOriginal.Command.Contains("--start Chat.exe"), "Il controllo non modifica percorso o backup");
var backupJson = System.Text.Json.JsonSerializer.Serialize(new Configuration { DisabledStartup = [scheduled, auditOriginal] });
var backupConfig = System.Text.Json.JsonSerializer.Deserialize<Configuration>(backupJson)!;
Check(backupConfig.DisabledStartup.Count == 2 && backupConfig.Items.Count == 0 && backupConfig.DisabledStartup[0].TaskXml == taskXml, "Disattivazione indipendente dalla sequenza conserva i backup dopo la riapertura");

var legacyConfig = System.Text.Json.JsonSerializer.Deserialize<Configuration>("""{"QuietStartup":true,"Items":[],"DisabledStartup":[]}""")!;
Check(legacyConfig.EnforceRules && legacyConfig.Corrections.Count == 0 && legacyConfig.KnownStartup == null, "Le impostazioni precedenti attivano il rispetto delle scelte senza segnalare tutte le app come nuove");
var rulesJson = System.Text.Json.JsonSerializer.Serialize(new Configuration { EnforceRules = false, KnownStartup = ["a"], Corrections = [new StartupCorrection { Name = "Discord", Detail = "test", When = new DateTime(2026, 12, 4, 9, 1, 0) }] });
var rulesConfig = System.Text.Json.JsonSerializer.Deserialize<Configuration>(rulesJson)!;
Check(!rulesConfig.EnforceRules && rulesConfig.KnownStartup!.Single() == "a" && rulesConfig.Corrections.Single().ToString() == "04/12 09:01 · Discord · test", "Scelte, app conosciute e correzioni persistono dopo la riapertura");

// An app that re-adds its own Run entry is switched off again; a new command becomes the backup.
var reapplyKey = @"Software\AppAvvioTests\" + Guid.NewGuid().ToString("N");
try
{
    var rule = new StartupEntry { Name = "Discord", Command = "\"C:\\Discord\\Update.exe\" --processStart Discord.exe", Source = "Registro utente", ValueKind = (int)Microsoft.Win32.RegistryValueKind.String };
    Microsoft.Win32.Registry.CurrentUser.CreateSubKey(reapplyKey).Dispose();
    Check(StartupCatalog.Reapply(rule, reapplyKey) == null, "Una voce ancora disattivata non viene toccata");
    using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(reapplyKey, true)) key!.SetValue(rule.Name, rule.Command);
    var detail = StartupCatalog.Reapply(rule, reapplyKey);
    using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(reapplyKey)) Check(detail != null && detail.Contains("di nuovo") && key!.GetValue(rule.Name) == null, "Una voce di registro riattivata dall’app viene disattivata di nuovo");
    using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(reapplyKey, true)) key!.SetValue(rule.Name, "\"C:\\Discord\\app-2\\Update.exe\" --processStart Discord.exe");
    detail = StartupCatalog.Reapply(rule, reapplyKey);
    Check(detail != null && detail.Contains("comando nuovo") && rule.Command.Contains("app-2"), "Un comando aggiornato dall’app diventa il nuovo backup");
    StartupCatalog.Restore(rule, reapplyKey);
    using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(reapplyKey)) Check(Equals(key!.GetValue(rule.Name), rule.Command), "Il ripristino usa il comando più recente");
}
finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(reapplyKey, false); }

var shortcutFolder = Path.Combine(Path.GetTempPath(), "AppAvvioTests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(shortcutFolder);
try
{
    var shortcut = new StartupEntry { Name = "Chat", Source = "Cartella utente", Location = Path.Combine(shortcutFolder, "Chat.lnk"), BackupPath = Path.Combine(shortcutFolder, "backup.lnk") };
    File.WriteAllText(shortcut.BackupPath, "v1");
    Check(StartupCatalog.Reapply(shortcut) == null, "Un collegamento ancora assente non viene toccato");
    File.WriteAllText(shortcut.Location, "v1");
    Check(StartupCatalog.Reapply(shortcut)!.Contains("di nuovo") && !File.Exists(shortcut.Location), "Un collegamento ricreato dall’app viene tolto di nuovo");
    File.WriteAllText(shortcut.Location, "v2");
    Check(StartupCatalog.Reapply(shortcut)!.Contains("comando nuovo") && File.ReadAllText(shortcut.BackupPath) == "v2" && !File.Exists(shortcut.Location), "Un collegamento modificato aggiorna la copia di ripristino");
}
finally { Directory.Delete(shortcutFolder, true); }

var storeManifest = """
<Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10" xmlns:uap5="http://schemas.microsoft.com/appx/manifest/uap/windows10/5" xmlns:desktop="http://schemas.microsoft.com/appx/manifest/desktop/windows10">
 <Identity Name="SpotifyAB.SpotifyMusic" Publisher="CN=Test" Version="1.0.0.0"/>
 <Properties><DisplayName>Spotify Music</DisplayName></Properties>
 <Applications>
  <Application Id="Spotify"><Extensions>
   <uap5:Extension Category="windows.startupTask" Executable="Spotify.exe"><uap5:StartupTask TaskId="SpotifyStartupTask" Enabled="true" DisplayName="Spotify"/></uap5:Extension>
  </Extensions></Application>
  <Application Id="Helper"><Extensions>
   <desktop:Extension Category="windows.startupTask" Executable="Helper.exe"><desktop:StartupTask TaskId="HelperTask" Enabled="false" DisplayName=""/></desktop:Extension>
  </Extensions></Application>
 </Applications>
</Package>
""";
var storeTasks = StoreStartup.ParseManifest(storeManifest);
Check(storeTasks.Count == 2 && storeTasks[0].TaskId == "SpotifyStartupTask" && storeTasks[0].AppId == "Spotify" && storeTasks[0].EnabledByDefault && !storeTasks[1].EnabledByDefault && storeTasks[1].DisplayName == "Spotify Music", "Le attività di avvio delle app Store vengono lette dal manifest");
var storeFull = "SpotifyAB.SpotifyMusic_1.2.3.0_x64__zpdnekdrzrea0";
Check(StoreStartup.FamilyName(storeFull) == "SpotifyAB.SpotifyMusic_zpdnekdrzrea0", "Nome della famiglia del pacchetto ricavato dal nome completo");
Check(StoreStartup.IsEnabledState(null, true) && !StoreStartup.IsEnabledState(null, false) && StoreStartup.IsEnabledState(2, false) && !StoreStartup.IsEnabledState(1, true), "Stato effettivo: registro se presente, altrimenti valore del manifest");
var storeEntry = StoreStartup.CreateEntry(storeFull, storeTasks[0], null);
Check(storeEntry.CanManage && storeEntry.IsEnabled && storeEntry.Name == "Spotify" && storeEntry.Command == @"shell:AppsFolder\SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "Le app Store sono gestibili e avviabili dalla sequenza");
Check(!StoreStartup.CreateEntry(storeFull, storeTasks[0], 4).CanManage, "Le app Store gestite da policy restano in sola lettura");
var storeItem = StartupCatalog.Prepare(storeEntry);
Check(storeItem.Path.EndsWith("explorer.exe", StringComparison.OrdinalIgnoreCase) && storeItem.Arguments == storeEntry.Command, "Un’app Store nella sequenza si apre tramite shell:AppsFolder");
var storeRoot = @"Software\AppAvvioTests\" + Guid.NewGuid().ToString("N");
try
{
    StoreStartup.Disable(storeEntry, storeRoot);
    Check(StoreStartup.ReadState(storeRoot, "SpotifyAB.SpotifyMusic_zpdnekdrzrea0", "SpotifyStartupTask") == 1, "Disattivazione come Gestione attività: l’app non può riattivarsi da sola");
    Check(!StoreStartup.Reapply(storeEntry, storeRoot), "Un’app Store disattivata non viene toccata");
    using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(storeRoot + @"\SpotifyAB.SpotifyMusic_zpdnekdrzrea0\SpotifyStartupTask", true)) key!.SetValue("State", 2);
    Check(StoreStartup.Reapply(storeEntry, storeRoot) && StoreStartup.ReadState(storeRoot, "SpotifyAB.SpotifyMusic_zpdnekdrzrea0", "SpotifyStartupTask") == 1, "Un’app Store riattivata viene disattivata di nuovo");
    StoreStartup.Restore(storeEntry, storeRoot);
    Check(StoreStartup.ReadState(storeRoot, "SpotifyAB.SpotifyMusic_zpdnekdrzrea0", "SpotifyStartupTask") == null, "Il ripristino torna al valore predefinito dell’app");
}
finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(storeRoot, false); }

var notes = UpdateService.FormatChangelog("""
<?xml version="1.0" encoding="UTF-8"?>
<feed xmlns="http://www.w3.org/2005/Atom" xmlns:media="http://search.yahoo.com/mrss/" xml:lang="en-US">
  <id>tag:github.com,2008:https://github.com/LoLler111/AppAvvio/releases</id>
  <link type="text/html" rel="alternate" href="https://github.com/LoLler111/AppAvvio/releases"/>
  <title>Release notes from AppAvvio</title>
  <updated>2026-12-01T13:42:09Z</updated>
  <entry>
    <id>tag:github.com,2008:Repository/1/v0.3.0</id>
    <updated>2026-11-02T08:00:00Z</updated>
    <link rel="alternate" type="text/html" href="https://github.com/LoLler111/AppAvvio/releases/tag/v0.3.0"/>
    <title>AppAvvio 0.3.0</title>
    <content type="html">&lt;h2&gt;Novità&lt;/h2&gt;
&lt;ul&gt;
&lt;li&gt;Avvio più &lt;strong&gt;rapido&lt;/strong&gt; &amp;amp; leggero&lt;/li&gt;
&lt;li&gt;Avviso per le app che si riattivano&lt;/li&gt;
&lt;/ul&gt;
&lt;p&gt;Le impostazioni&lt;br&gt;restano.&lt;/p&gt;</content>
    <author><name>github-actions[bot]</name></author>
  </entry>
  <entry>
    <id>tag:github.com,2008:Repository/1/v0.2.0</id>
    <updated>2026-10-22T12:00:00Z</updated>
    <link rel="alternate" type="text/html" href="https://github.com/LoLler111/AppAvvio/releases/tag/v0.2.0"/>
    <title>AppAvvio 0.2.0</title>
    <content type="html">&lt;p&gt;Interfaccia e aggiornamenti&lt;/p&gt;</content>
  </entry>
</feed>
""");
Check(notes.Contains("v0.3.0  ·  02/11/2026") && notes.Contains("v0.2.0  ·  22/10/2026") && notes.IndexOf("v0.3.0") < notes.IndexOf("v0.2.0"), "Il changelog elenca le release del feed, dalla più recente");
Check(notes.Contains("## Novità\n\n- Avvio più rapido & leggero\n- Avviso per le app che si riattivano\n\nLe impostazioni\nrestano.") && !notes.Contains("<"), "Le note in HTML del feed diventano testo semplice");
Check(UpdateService.FormatChangelog("""<feed xmlns="http://www.w3.org/2005/Atom"><title>Release notes from AppAvvio</title></feed>""").Contains("Nessuna"), "Gestione repository senza release");
Velopack.VelopackApp.Build().Run();
Check(!new UpdateService().IsInstalled, "La build di sviluppo non tenta di aggiornarsi come installazione");

if (args.Contains("--github"))
{
    var cache = Path.GetFullPath("artifacts/update-test");
    Directory.CreateDirectory(cache);
    var locator = new Velopack.Locators.TestVelopackLocator("AppAvvio", "0.1.0", cache);
    var updater = new UpdateService(locator);
    var update = await updater.CheckAsync();
    Check(update != null && update.TargetFullRelease.Version.ToString() == UpdateService.CurrentVersion, "GitHub (releases/latest/download) propone la release pubblicata a un client precedente");
    await updater.DownloadAsync(update!, _ => { });
    Check(File.Exists(Path.Combine(cache, update!.TargetFullRelease.FileName)), "Download e verifica integrità del pacchetto GitHub completati");
    var current = new UpdateService(new Velopack.Locators.TestVelopackLocator("AppAvvio", UpdateService.CurrentVersion, cache));
    Check(await current.CheckAsync() == null, "La versione corrente non propone reinstallazioni");
}

if (args.Contains("--scheduler-integration"))
{
    dynamic service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")!)!;
    service.Connect();
    dynamic rootFolder = service.GetFolder("\\");
    var folderName = "AppAvvioTest-" + Guid.NewGuid().ToString("N");
    dynamic folder = rootFolder.CreateFolder(folderName);
    try
    {
        dynamic registered = folder.RegisterTask("Test", taskXml, 2, fixtureSid, null, 3);
        var entry = ScheduledStartup.Parse("Test", "\\" + folderName + "\\Test", (string)registered.Xml, fixtureSid)!;
        Check(entry.CanManage, "Attività reale riconosciuta come compatibile");
        Check(StartupCatalog.Read().Any(x => x.Location == entry.Location), "Scansione ricorsiva trova una attività nella sottocartella di prova");
        StartupCatalog.Disable(entry);
        Check(!(bool)folder.GetTask("Test").Enabled, "Disattivazione reale della sola attività di prova");
        StartupCatalog.Restore(entry);
        Check((bool)folder.GetTask("Test").Enabled, "Ripristino reale dello stato originale");
        registered = folder.RegisterTask("Test", taskXml.Replace("test.txt", "changed.txt"), 6, fixtureSid, null, 3);
        try { StartupCatalog.Disable(entry); throw new Exception("Attività modificata disabilitata"); } catch (IOException) { }
        Check((bool)folder.GetTask("Test").Enabled, "Attività modificata conservata senza interventi");
    }
    finally
    {
        try { folder.DeleteTask("Test", 0); }
        finally { rootFolder.DeleteFolder(folderName, 0); }
    }
}

if (args.Contains("--scheduler-integration") && !ScheduledStartup.OwnTaskExists())
{
    // Only when AppAvvio is not already registered for this user, so a real registration is never removed.
    try
    {
        ScheduledStartup.RegisterOwnTask(@"C:\missing-appavvio-test\AppAvvio.exe", "--startup");
        Check(ScheduledStartup.OwnTaskMatches(@"C:\missing-appavvio-test\AppAvvio.exe", "--startup"), "Registrazione reale dell’attività di accesso per l’utente corrente");
        Check(!StartupCatalog.Read().Any(x => x.Location == ScheduledStartup.OwnTaskPath), "L’attività di AppAvvio non compare tra gli avvii da gestire");
    }
    finally { ScheduledStartup.DeleteOwnTask(); }
    Check(!ScheduledStartup.OwnTaskExists(), "Rimozione reale dell’attività di accesso");
}

if (args.Contains("--render"))
{
    Exception? failure = null;
    var thread = new Thread(() =>
    {
        try
        {
            var app = new App();
            app.InitializeComponent();
            var window = new MainWindow(preview: true);
            var grid = (DataGrid)window.FindName("AppsGrid");
            var previewItems = (System.Collections.ObjectModel.ObservableCollection<LaunchItem>)grid.ItemsSource;
            if (previewItems.Count == 0)
            {
                previewItems.Add(new LaunchItem { Name = "Discord", Path = @"C:\Discord\Update.exe", Health = "Avvio Windows riattivato", DelaySeconds = 0 });
                previewItems.Add(new LaunchItem { Name = "Steam", Path = @"C:\Steam\Steam.exe", Health = "Configurazione OK", DelaySeconds = 90 });
            }
            var root = (FrameworkElement)window.Content;
            Directory.CreateDirectory("artifacts/screenshots");
            void Render(string name, int width, int height)
            {
                root.Measure(new Size(width, height));
                root.Arrange(new Rect(0, 0, width, height));
                root.UpdateLayout();
                System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
                root.UpdateLayout();
                var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(root);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var file = File.Create("artifacts/screenshots/" + name + ".png");
                encoder.Save(file);
            }
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            typeof(MainWindow).GetField("lastRun", flags)!.SetValue(window, new LastRunInfo { Started = new DateTime(2026, 12, 4, 8, 31, 2), Seconds = 41.2, Marks = [
                new() { Name = "Discord", Offset = 0.4, Ok = true }, new() { Name = "Outlook", Offset = 10.6, Ok = true }, new() { Name = "Spotify", Offset = 20.9, Ok = true }, new() { Name = "Steam", Offset = 40.8, Ok = false } ] });
            typeof(MainWindow).GetMethod("DrawTimeline", flags)!.Invoke(window, null);
            Render("sequence", 1180, 760);
            Render("sequence-small", 900, 580);
            var scroller = FindVisual<ScrollViewer>(grid);
            Check(scroller != null && scroller.ScrollableWidth == 0, "La sequenza non richiede scorrimento orizzontale alla larghezza minima");
            Check(grid.Columns[1].ActualWidth > 160, "Il nome dell’app mantiene spazio leggibile nella finestra compatta");
            var enabledBox = FindVisual<CheckBox>(grid)!;
            var toggled = (LaunchItem)enabledBox.DataContext;
            enabledBox.IsChecked = false;
            enabledBox.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            Check(!toggled.Enabled && toggled.HealthLabel == "In pausa", "L’interruttore mette in pausa l’app senza rimuoverla");
            enabledBox.IsChecked = true;
            enabledBox.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            grid.SelectedIndex = 1;
            ((Button)window.FindName("UpButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(previewItems[0].Name == "Steam" && previewItems[0].Order == 1 && previewItems[1].Order == 2, "Il riordino aggiorna ordine e selezione senza scrivere le impostazioni reali");
            ((RadioButton)window.FindName("WindowsNav")).IsChecked = true;
            var fixtures = new List<StartupEntry> {
                new() { Name = "Discord", Source = "Registro utente", IsEnabled = true },
                new() { Name = "Steam", Source = "Cartella utente", IsEnabled = true },
                new() { Name = "Attività di sistema", Source = "Task Scheduler", ManualReason = "attività di Windows" }
            };
            typeof(MainWindow).GetField("allWindowsItems", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(window, fixtures);
            var filter = (TextBox)window.FindName("WindowsSearch");
            filter.Text = "Discord";
            var windowsList = (ListBox)window.FindName("WindowsApps");
            Check(windowsList.Items.Count == 1, "La ricerca degli avvii filtra per nome");
            filter.Text = "";
            Check(windowsList.Items.Count == 2, "Le voci di sistema sono nascoste nella vista semplice");
            var systemCheck = (CheckBox)window.FindName("ShowSystemCheck");
            systemCheck.IsChecked = true;
            systemCheck.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            Check(windowsList.Items.Count == 3, "Le voci di sistema restano consultabili su richiesta");
            windowsList.SelectedIndex = 2;
            Check(!((Button)window.FindName("ImportButton")).IsEnabled && !((Button)window.FindName("ToggleStartupButton")).IsEnabled, "Le azioni non supportate sulle voci di sistema sono disabilitate");
            windowsList.SelectedIndex = 0;
            Render("windows-small", 900, 580);
            Console.WriteLine($"INFO: altezza campo di ricerca {filter.ActualHeight:0} px");
            ((RadioButton)window.FindName("UpdatesNav")).IsChecked = true;
            Render("updates", 1180, 760);
            Check(((TextBlock)window.FindName("StatusText")).Visibility == Visibility.Collapsed, "Gli aggiornamenti non mostrano messaggi della sequenza");
            ((RadioButton)window.FindName("SequenceNav")).IsChecked = true;
            previewItems.Clear();
            Check(!((Button)window.FindName("RunButton")).IsEnabled, "Una sequenza vuota non propone un avvio senza effetto");
            Render("empty-small", 900, 580);
            var editor = new AppEditor(new LaunchItem { Name = "Discord", Path = first.Path, Health = "Configurazione OK", DelaySeconds = 30 }, _ => true);
            root = (FrameworkElement)editor.Content;
            Render("edit-app", 544, 600);
            FindVisual<Expander>(root)!.IsExpanded = true;
            Render("edit-advanced", 544, 600);
            editor.Close();
            var picker = new AppPicker([new AvailableApp("Discord", first.Path), new AvailableApp("Steam", second.Path)]);
            root = (FrameworkElement)picker.Content;
            Render("add-app", 544, 560);
            FindVisual<TextBox>(root)!.Text = "Steam";
            Check(FindVisual<ListBox>(root)!.Items.Count == 1, "Il selettore delle app consente la ricerca per nome");
            picker.Close();
            window.Close();
        }
        catch (Exception ex) { failure = ex; }
    });
    thread.SetApartmentState(ApartmentState.STA);
    thread.Start();
    thread.Join();
    if (failure != null) throw failure;
    Console.WriteLine("PASS: Rendering WPF delle tre pagine, stato vuoto e modifica app");
}

static T? FindVisual<T>(DependencyObject root) where T : DependencyObject
{
    for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
    {
        var child = VisualTreeHelper.GetChild(root, i);
        if (child is T match) return match;
        if (FindVisual<T>(child) is T nested) return nested;
    }
    return null;
}

