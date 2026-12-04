using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Velopack;

namespace AppAvvio;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<LaunchItem> items = [];
    private readonly ObservableCollection<StartupEntry> windowsItems = [];
    private readonly List<StartupEntry> disabledStartup = [];
    private readonly List<StartupCorrection> corrections = [];
    private readonly HashSet<string> newStartup = [];
    private List<string>? knownStartup;
    private readonly UpdateService updates = new();
    private readonly bool previewMode;
    private List<StartupEntry> snapshot = [];
    private List<StartupEntry> allWindowsItems = [];
    private bool scanPartial = true, scanning, scanCompleted, loadFailed, saveFailed, updateBusy, closing, loginStart;
    private CancellationTokenSource? running;
    private UpdateInfo? availableUpdate;
    private Point dragOrigin;
    private bool CanEdit => running == null && !updateBusy && !loadFailed && !closing;
    public bool QuietStartup => !loadFailed && QuietCheck.IsChecked == true;
    public Action<string>? NotifyProblem { get; set; }

    public MainWindow(bool preview = false)
    {
        previewMode = preview;
        InitializeComponent();
        FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
        FontSize = 14;
        Foreground = (System.Windows.Media.Brush)FindResource("Ink");
        AppsGrid.ItemsSource = items;
        WindowsApps.ItemsSource = windowsItems;
        VersionText.Text = "Versione installata: " + UpdateService.CurrentVersion;
        SidebarVersion.Text = "Versione " + UpdateService.CurrentVersion;
        try
        {
            var config = preview ? new Configuration() : SettingsStore.Load();
            foreach (var item in config.Items) items.Add(item);
            disabledStartup.AddRange(config.DisabledStartup);
            corrections.AddRange(config.Corrections);
            knownStartup = config.KnownStartup;
            QuietCheck.IsChecked = config.QuietStartup;
            EnforceCheck.IsChecked = config.EnforceRules;
            LoginCheck.IsChecked = !preview && StartupService.IsRegistered();
            var cache = Path.Combine(SettingsStore.Folder, "changelog.txt");
            if (!preview && File.Exists(cache)) Changelog.Text = File.ReadAllText(cache);
        }
        catch (Exception ex)
        {
            loadFailed = true;
            StatusText.Text = "Non riesco a leggere le impostazioni. I dati sono stati conservati. " + ex.Message;
            SaveState.Text = "Impostazioni non caricate";
        }
        items.CollectionChanged += (_, _) => UpdateControls();
        ShowCorrections();
        UpdateControls();
        if (!preview) Loaded += async (_, _) => { if (!scanCompleted && !loginStart) await RefreshCatalogAsync(); };
        Closing += OnClosing;
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (updateBusy) { e.Cancel = true; StatusText.Text = "Attendi il completamento dell’aggiornamento."; return; }
        if (saveFailed && !SaveConfiguration())
        {
            e.Cancel = MessageBox.Show(this, "Non riesco a salvare. Vuoi chiudere comunque? Le ultime modifiche potrebbero non essere conservate.", "Salvataggio non riuscito", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes;
            if (e.Cancel) return;
        }
        EnforceRules(); // Leaves the next sign-in clean even if an app re-added itself during this session.
        running?.Cancel();
        closing = true;
    }

    private void UpdateControls()
    {
        if (StopButton == null) return;
        var selected = AppsGrid.SelectedItem as LaunchItem;
        var index = AppsGrid.SelectedIndex;
        EmptyState.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SequenceSummary.Text = items.Count == 0 ? "Un piccolo passo per iniziare meglio" : $"{items.Count} app · {items.Count(x => x.Enabled)} attive";
        var problems = items.Count(x => x.Enabled && x.Health != "Configurazione OK");
        if (problems > 0) SequenceSummary.Text += $" · {problems} da controllare";
        AppsGrid.IsEnabled = CanEdit;
        AddButton.IsEnabled = CanEdit;
        LoginCheck.IsEnabled = CanEdit;
        QuietCheck.IsEnabled = CanEdit;
        UpButton.IsEnabled = CanEdit && index > 0;
        DownButton.IsEnabled = CanEdit && index >= 0 && index < items.Count - 1;
        EditButton.IsEnabled = CanEdit && selected != null;
        RemoveButton.IsEnabled = CanEdit && !scanning && selected != null;
        RemoveButton.Content = selected?.OriginalStartup != null ? "Torna all’avvio di Windows" : "Togli dalla sequenza";
        RunButton.IsEnabled = CanEdit && items.Any(x => x.Enabled);
        StopButton.IsEnabled = running != null;
        RefreshButton.IsEnabled = !scanning && !updateBusy && running == null;
        InstallUpdateButton.IsEnabled = availableUpdate != null && CanEdit;
        for (var i = 0; i < items.Count; i++)
            if (items[i].Order != i + 1) { items[i].Order = i + 1; items[i].Refresh(); }
        WindowsSelectionChanged(this, new SelectionChangedEventArgs(System.Windows.Controls.Primitives.Selector.SelectionChangedEvent, Array.Empty<object>(), Array.Empty<object>()));
    }

    private void SequenceSelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateControls();

    private bool SaveConfiguration()
    {
        if (previewMode) return true;
        if (loadFailed) { StatusText.Text = "Le impostazioni non sono leggibili. Il salvataggio è bloccato per conservare i dati."; return false; }
        try
        {
            SettingsStore.Save(new Configuration { Items = items.ToList(), DisabledStartup = disabledStartup.ToList(), Repository = UpdateService.Repository, QuietStartup = QuietCheck.IsChecked == true,
                EnforceRules = EnforceCheck.IsChecked == true, Corrections = corrections.ToList(), KnownStartup = knownStartup?.ToList() });
            saveFailed = false;
            SaveState.Text = "Tutte le modifiche sono salvate";
            return true;
        }
        catch (Exception ex)
        {
            saveFailed = true;
            SaveState.Text = "Salvataggio non riuscito";
            StatusText.Text = "Non riesco a salvare le modifiche. " + ex.Message;
            return false;
        }
    }

    private void AddApp(object sender, RoutedEventArgs e)
    {
        if (!CanEdit) return;
        var picker = new AppPicker { Owner = this };
        if (picker.ShowDialog() != true) return;
        var added = picker.Selected.Where(app => !items.Any(x => string.Equals(x.Path, app.Path, StringComparison.OrdinalIgnoreCase)))
            .Select(app => new LaunchItem { Name = app.Name, Path = app.Path }).ToList();
        foreach (var item in added) items.Add(item);
        if (!SaveConfiguration()) { foreach (var item in added) items.Remove(item); }
        else StatusText.Text = added.Count == 0 ? "Queste app sono già nella sequenza." : $"{added.Count} app aggiunte. Seleziona un’app e premi Modifica per scegliere l’attesa.";
        AuditCurrent();
    }

    private void EditSelected(object sender, RoutedEventArgs e)
    {
        if (!CanEdit || AppsGrid.SelectedItem is not LaunchItem item) return;
        if (e is MouseButtonEventArgs mouse && ItemsControl.ContainerFromElement(AppsGrid, mouse.OriginalSource as DependencyObject) is not DataGridRow) return;
        var editor = new AppEditor(item, edited =>
        {
            var index = items.IndexOf(item);
            items[index] = edited;
            if (!SaveConfiguration()) { items[index] = item; AppsGrid.SelectedItem = item; return false; }
            AppsGrid.SelectedItem = edited;
            AuditCurrent();
            StatusText.Text = edited.Name + ": modifiche salvate.";
            return true;
        }) { Owner = this };
        editor.ShowDialog();
    }

    private void ToggleItem(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox box || box.DataContext is not LaunchItem item) return;
        if (!CanEdit) { item.Refresh(); return; }
        var previous = item.Enabled;
        item.Enabled = box.IsChecked == true;
        if (!SaveConfiguration()) item.Enabled = previous;
        else StatusText.Text = item.Enabled ? item.Name + " sarà avviata nella sequenza." : item.Name + " è in pausa e non sarà avviata da AppAvvio.";
        item.Refresh();
        UpdateControls();
    }

    private void MoveUp(object sender, RoutedEventArgs e) => Move(-1);
    private void MoveDown(object sender, RoutedEventArgs e) => Move(1);
    private void Move(int offset)
    {
        if (!CanEdit) return;
        var index = AppsGrid.SelectedIndex;
        if (index >= 0 && index + offset >= 0 && index + offset < items.Count) Reorder(index, index + offset);
    }
    private void Reorder(int from, int to)
    {
        var selected = items[from];
        items.Move(from, to);
        if (!SaveConfiguration()) items.Move(to, from);
        AppsGrid.SelectedItem = selected;
        UpdateControls();
    }
    private void DragStart(object sender, MouseButtonEventArgs e) => dragOrigin = e.GetPosition(AppsGrid);
    private void DragMove(object sender, MouseEventArgs e)
    {
        if (CanEdit && e.LeftButton == MouseButtonState.Pressed && Math.Abs(e.GetPosition(AppsGrid).Y - dragOrigin.Y) > SystemParameters.MinimumVerticalDragDistance && AppsGrid.SelectedItem is LaunchItem item)
            DragDrop.DoDragDrop(AppsGrid, item, DragDropEffects.Move);
    }
    private void DropItem(object sender, DragEventArgs e)
    {
        if (!CanEdit || e.Data.GetData(typeof(LaunchItem)) is not LaunchItem item) return;
        var row = ItemsControl.ContainerFromElement(AppsGrid, e.OriginalSource as DependencyObject) as DataGridRow;
        if (row?.Item is LaunchItem target && target != item && items.Contains(item)) Reorder(items.IndexOf(item), items.IndexOf(target));
    }

    private void RemoveApp(object sender, RoutedEventArgs e)
    {
        if (!CanEdit || scanning || AppsGrid.SelectedItem is not LaunchItem item) return;
        if (item.OriginalStartup != null && MessageBox.Show(this,
            "Questa app tornerà ad avviarsi direttamente con Windows, senza l’ordine e l’attesa di AppAvvio. Vuoi continuare?",
            "Torna all’avvio di Windows", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        if (!SaveConfiguration()) return;
        try
        {
            if (item.OriginalStartup != null) StartupCatalog.Restore(item.OriginalStartup);
            var index = items.IndexOf(item);
            items.Remove(item);
            if (!SaveConfiguration())
            {
                items.Insert(index, item);
                if (item.OriginalStartup != null) StartupCatalog.Disable(item.OriginalStartup);
                return;
            }
            StatusText.Text = item.OriginalStartup == null ? "App tolta dalla sequenza. Non è stata disinstallata." : item.Name + " tornerà ad avviarsi con Windows.";
        }
        catch (Exception ex) { StatusText.Text = "Non riesco a completare la rimozione. " + ex.Message; }
        RefreshWindows(this, new RoutedEventArgs());
    }

    private async void RefreshWindows(object sender, RoutedEventArgs e) => await RefreshCatalogAsync();
    private async Task RefreshCatalogAsync()
    {
        if (scanning || previewMode) return;
        scanning = true;
        WindowsStatus.Text = "Sto cercando le app…";
        UpdateControls();
        try
        {
            var result = await Task.Run(() =>
            {
                var entries = StartupCatalog.Read(includeDisabled: true);
                return (Entries: entries, Warnings: StartupCatalog.Warnings.ToList());
            });
            if (closing) return;
            snapshot = result.Entries;
            scanPartial = result.Warnings.Count > 0;
            allWindowsItems = snapshot.Where(x => x.IsEnabled).ToList();
            foreach (var entry in disabledStartup.Where(x => !snapshot.Any(s => s.Identity == x.Identity && s.IsEnabled)))
            {
                var disabled = snapshot.FirstOrDefault(x => x.Identity == entry.Identity) ?? entry;
                disabled.IsEnabled = false;
                allWindowsItems.Add(disabled);
            }
            // Originals of the apps in the sequence, so every startup app and its rule is in one list.
            foreach (var original in items.Select(x => x.OriginalStartup).OfType<StartupEntry>().Where(o => !allWindowsItems.Any(x => x.Identity == o.Identity)))
            {
                var shown = (snapshot.FirstOrDefault(x => x.Identity == original.Identity) ?? original).Copy();
                shown.IsEnabled = false;
                allWindowsItems.Add(shown);
            }
            DetectNewStartup();
            FilterWindows(this, new RoutedEventArgs());
            WindowsStatus.ToolTip = scanPartial ? string.Join(Environment.NewLine, result.Warnings) : null;
            AuditCurrent();
        }
        catch (Exception ex)
        {
            scanPartial = true;
            WindowsStatus.Text = "Non riesco a completare la ricerca. Premi Aggiorna elenco per riprovare.";
            WindowsStatus.ToolTip = ex.Message;
            AuditCurrent();
        }
        finally { scanning = false; scanCompleted = true; UpdateControls(); }
    }

    private void AuditCurrent()
    {
        foreach (var item in items) item.Health = SequenceAudit.Check(item, snapshot, scanPartial);
        var count = items.Count(x => x.Enabled && x.Health != "Configurazione OK");
        var returned = ReturnedToWindows();
        SequenceHealthText.Text = count == 0 ? "" : returned.Length > 0 ? returned : $"{count} app da controllare. Seleziona un’app e premi Modifica per i dettagli.";
        SequenceHealthText.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateControls();
    }

    private LaunchItem? SequenceItemFor(StartupEntry entry) => items.FirstOrDefault(x => x.OriginalStartup?.Identity == entry.Identity);
    private bool HasRule(StartupEntry entry) => SequenceItemFor(entry) != null || disabledStartup.Any(x => x.Identity == entry.Identity);
    private string RuleLabel(StartupEntry entry)
    {
        if (SequenceItemFor(entry) is LaunchItem item) return entry.IsEnabled ? "Riattivata dall’app · da correggere" : "Nella sequenza · n. " + (items.IndexOf(item) + 1);
        if (!entry.IsEnabled) return disabledStartup.Any(x => x.Identity == entry.Identity) ? "Disattivata da AppAvvio" : "Disattivata";
        if (disabledStartup.Any(x => x.Identity == entry.Identity)) return "Riattivata dall’app · da correggere";
        return newStartup.Contains(entry.Identity) ? "Nuova · lasciata a Windows" : "Lasciata a Windows";
    }

    // New entries are pointed out, never changed: the user decides what to do with them.
    private void DetectNewStartup()
    {
        var enabled = snapshot.Where(x => x.IsEnabled).ToList();
        if (knownStartup == null)
        {
            knownStartup = enabled.Select(x => x.Identity).Distinct().ToList();
            SaveConfiguration();
            return;
        }
        var fresh = enabled.Where(x => !knownStartup.Contains(x.Identity)).ToList();
        if (fresh.Count == 0) return;
        knownStartup.AddRange(fresh.Select(x => x.Identity).Distinct());
        foreach (var entry in fresh) newStartup.Add(entry.Identity);
        SaveConfiguration();
        var names = fresh.Where(x => x.CanManage && !HasRule(x)).Select(x => x.Name).Distinct().ToList();
        if (names.Count == 0) return;
        var message = (names.Count == 1 ? "Nuova app nell’avvio di Windows: " : "Nuove app nell’avvio di Windows: ") + string.Join(", ", names)
            + ". Apri Avvio di Windows per scegliere se disattivarla, metterla nella sequenza o lasciarla com’è.";
        StatusText.Text = message;
        NotifyProblem?.Invoke(message);
    }

    /// <summary>
    /// Applies again the user's choices (disabled, or moved into the sequence) to apps that switched their own
    /// startup back on. It only reads a few known entries, so it is fast enough to run before the sequence.
    /// </summary>
    public void EnforceRules()
    {
        if (previewMode || loadFailed || updateBusy || EnforceCheck.IsChecked != true) return;
        var found = new List<StartupCorrection>();
        var failures = new List<string>();
        void Apply(StartupEntry entry, LaunchItem? item)
        {
            try
            {
                var oldCommand = entry.Command;
                if (StartupCatalog.Reapply(entry) is not string detail) return;
                if (item != null && oldCommand != entry.Command) FollowNewCommand(item, oldCommand, entry.Command);
                found.Add(new StartupCorrection { When = DateTime.Now, Name = item?.Name ?? entry.Name, Detail = detail });
            }
            catch (Exception ex) { failures.Add((item?.Name ?? entry.Name) + ": " + ex.Message); }
        }
        foreach (var item in items.Where(x => x.OriginalStartup != null).ToList()) Apply(item.OriginalStartup!, item);
        foreach (var entry in disabledStartup.ToList()) Apply(entry, null);
        if (failures.Count > 0) StatusText.Text = "Non riesco a ridisattivare alcuni avvii. " + string.Join("; ", failures);
        if (found.Count == 0) return;
        var firstTime = found.Select(x => x.Name).Distinct().Where(name => !corrections.Any(x => x.Name == name)).ToList();
        corrections.InsertRange(0, found);
        if (corrections.Count > 30) corrections.RemoveRange(30, corrections.Count - 30);
        SaveConfiguration();
        ShowCorrections();
        var names = found.Select(x => x.Name).Distinct().ToList();
        var message = string.Join(", ", names) + (names.Count == 1 ? " aveva riattivato da sola" : " avevano riattivato da sole") + " il proprio avvio con Windows: AppAvvio l’ha disattivato di nuovo.";
        if (failures.Count == 0) StatusText.Text = message;
        // Only the first correction of an app is notified: apps such as Discord repeat it at every start.
        if (firstTime.Count > 0)
            NotifyProblem?.Invoke(message + " Succederà a ogni accesso finché l’opzione di avvio automatico resta attiva nell’app"
                + (firstTime.Any(x => x.Contains("Discord", StringComparison.OrdinalIgnoreCase)) ? " (Discord: Impostazioni → Impostazioni di Windows → Apri Discord)." : "."));
    }

    // After an app update the startup command may point to a new path: the sequence follows it.
    private static void FollowNewCommand(LaunchItem item, string oldCommand, string newCommand)
    {
        try
        {
            var (oldPath, oldArgs) = StartupCatalog.ParseCommand(oldCommand);
            if (!string.Equals(Environment.ExpandEnvironmentVariables(item.Path), oldPath, StringComparison.OrdinalIgnoreCase) || item.Arguments.Trim() != oldArgs.Trim()) return;
            (item.Path, item.Arguments) = StartupCatalog.ParseCommand(newCommand);
            item.Refresh();
        }
        catch (InvalidDataException) { }
    }

    private void ShowCorrections()
    {
        if (CorrectionsText == null) return;
        CorrectionsText.Visibility = corrections.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        CorrectionsText.Text = "Correzioni automatiche recenti:\n" + string.Join("\n", corrections.Take(3))
            + "\nPer annullare, seleziona l’app e premi Riattiva avvio, oppure Torna all’avvio di Windows nella sequenza.";
        CorrectionsText.ToolTip = string.Join(Environment.NewLine, corrections);
    }

    private void ToggleEnforce(object sender, RoutedEventArgs e)
    {
        if (!SaveConfiguration()) { EnforceCheck.IsChecked = EnforceCheck.IsChecked != true; return; }
        StatusText.Text = EnforceCheck.IsChecked == true ? "A ogni accesso AppAvvio farà rispettare le tue scelte di avvio." : "AppAvvio non ridisattiverà più automaticamente gli avvii riattivati dalle app.";
        if (EnforceCheck.IsChecked == true) { EnforceRules(); RefreshWindows(this, new RoutedEventArgs()); }
    }

    private void FilterWindows(object sender, RoutedEventArgs e)
    {
        if (WindowsApps == null || ShowSystemCheck == null || WindowsSearch == null) return;
        foreach (var entry in allWindowsItems) entry.RuleLabel = RuleLabel(entry);
        var selected = (WindowsApps.SelectedItem as StartupEntry)?.Identity;
        windowsItems.Clear();
        foreach (var item in allWindowsItems.Where(x => (ShowSystemCheck.IsChecked == true || x.CanManage) && x.Name.Contains(WindowsSearch.Text.Trim(), StringComparison.CurrentCultureIgnoreCase)))
            windowsItems.Add(item);
        WindowsApps.SelectedItem = windowsItems.FirstOrDefault(x => x.Identity == selected);
        WindowsStatus.Text = windowsItems.Count == 0 ? "Nessuna app trovata con questi filtri." : $"{windowsItems.Count} voci nell’elenco.";
        if (scanPartial) WindowsStatus.Text += " Alcune voci non sono state verificate. Puoi riprovare con Aggiorna elenco.";
    }
    private void WindowsSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ToggleStartupButton == null || ImportButton == null) return;
        var entry = WindowsApps.SelectedItem as StartupEntry;
        var inSequence = entry != null && SequenceItemFor(entry) != null;
        var ruledDisabled = entry != null && disabledStartup.Any(x => x.Identity == entry.Identity);
        ImportButton.IsEnabled = CanEdit && !scanning && entry?.CanManage == true && entry.IsEnabled && !inSequence && !ruledDisabled;
        ToggleStartupButton.Content = entry?.IsEnabled == false || ruledDisabled ? "Riattiva avvio" : "Disattiva avvio";
        ToggleStartupButton.IsEnabled = CanEdit && !scanning && entry?.CanManage == true && !inSequence && (entry.IsEnabled || ruledDisabled);
        ToggleStartupButton.ToolTip = entry?.CanManage == false ? entry.FriendlyDescription
            : inSequence ? "Questa app è nella sequenza: per restituirla a Windows usa Torna all’avvio di Windows nella pagina La tua sequenza."
            : "Cambia solo l’avvio automatico dell’app selezionata";
    }
    private void ImportSelected(object sender, RoutedEventArgs e)
    {
        if (!CanEdit || scanning || WindowsApps.SelectedItem is not StartupEntry entry || !entry.IsEnabled || !entry.CanManage || !SaveConfiguration()) return;
        if (MessageBox.Show(this, "AppAvvio aprirà questa app al posto di Windows, rispettando l’ordine e l’attesa della sequenza. Verrà attivato anche l’avvio automatico di AppAvvio.", "Sposta " + entry.Name, MessageBoxButton.OKCancel, MessageBoxImage.Information) != MessageBoxResult.OK) return;
        LaunchItem? item = null;
        bool originalDisabled = false;
        try
        {
            if (items.Any(x => x.OriginalStartup?.Identity == entry.Identity))
                throw new InvalidOperationException("Questa app è già nella sequenza. Controlla i suoi dettagli.");
            item = StartupCatalog.Prepare(entry);
            items.Add(item);
            if (!SaveConfiguration()) { items.Remove(item); return; }
            StartupService.Register(true);
            LoginCheck.IsChecked = true;
            StartupCatalog.Disable(entry);
            originalDisabled = true;
            disabledStartup.RemoveAll(x => x.Identity == entry.Identity);
            if (!SaveConfiguration()) return; // Keep the durable item and its recovery data.
            StatusText.Text = entry.Name + " è nella tua sequenza. Puoi scegliere l’attesa con Modifica.";
            SequenceNav.IsChecked = true;
            AppsGrid.SelectedItem = item;
        }
        catch (Exception ex)
        {
            if (item != null && !originalDisabled) { items.Remove(item); SaveConfiguration(); }
            StatusText.Text = "Spostamento non completato. " + ex.Message;
        }
        finally { RefreshWindows(this, new RoutedEventArgs()); }
    }

    private void ToggleWindowsStartup(object sender, RoutedEventArgs e)
    {
        if (!CanEdit || scanning || WindowsApps.SelectedItem is not StartupEntry entry || !entry.CanManage || !SaveConfiguration()) return;
        try
        {
            var ruled = disabledStartup.FirstOrDefault(x => x.Identity == entry.Identity);
            if (entry.IsEnabled && ruled == null)
            {
                if (entry.Source == "Cartella utente") StartupCatalog.BackupShortcut(entry);
                var previous = disabledStartup.FirstOrDefault(x => x.Identity == entry.Identity);
                if (previous != null) disabledStartup.Remove(previous);
                disabledStartup.Add(entry);
                if (!SaveConfiguration())
                {
                    disabledStartup.Remove(entry);
                    if (previous != null) disabledStartup.Add(previous);
                    return;
                }
                try { StartupCatalog.Disable(entry); }
                catch
                {
                    disabledStartup.Remove(entry);
                    if (previous != null) disabledStartup.Add(previous);
                    SaveConfiguration();
                    throw;
                }
                StatusText.Text = entry.Name + " non si aprirà più con Windows. Puoi riattivarla qui.";
            }
            else
            {
                var backup = ruled ?? throw new InvalidOperationException("Usa le impostazioni di Windows per riattivare questa voce.");
                // An app that already switched itself back on only needs the rule removed.
                if (!entry.IsEnabled) StartupCatalog.Restore(backup);
                disabledStartup.Remove(backup);
                if (!SaveConfiguration()) { disabledStartup.Add(backup); return; }
                StatusText.Text = entry.Name + " si aprirà di nuovo con Windows.";
            }
        }
        catch (Exception ex) { StatusText.Text = "Operazione non completata. " + ex.Message; }
        finally { RefreshWindows(this, new RoutedEventArgs()); }
    }

    private async void Run(object sender, RoutedEventArgs e) => await RunSequence();
    private async Task RunSequence()
    {
        if (!CanEdit || !items.Any(x => x.Enabled) || !SaveConfiguration()) return;
        running = new CancellationTokenSource();
        foreach (var item in items) item.Status = item.Enabled ? "Da avviare" : "In pausa";
        UpdateControls();
        try
        {
            StatusText.Text = "Sto avviando le tue app…";
            await StartupService.RunAsync(items.ToList(), running.Token);
            var failures = items.Count(x => x.Enabled && (x.Status == "File non trovato" || x.Status.StartsWith("Errore:")));
            StatusText.Text = failures == 0 ? "Sequenza completata." : $"Sequenza completata: {failures} app non avviate. Controlla la colonna Esecuzione.";
            if (failures > 0) NotifyProblem?.Invoke(StatusText.Text);
        }
        catch (OperationCanceledException) { StatusText.Text = "Sequenza interrotta. Le app già aperte rimangono aperte."; }
        finally { running.Dispose(); running = null; UpdateControls(); }
    }
    private void Stop(object sender, RoutedEventArgs e) => running?.Cancel();
    public void StopSequence() => running?.Cancel();
    private void ToggleQuiet(object sender, RoutedEventArgs e)
    {
        if (!SaveConfiguration()) QuietCheck.IsChecked = QuietCheck.IsChecked != true;
    }
    private void OpenStartupOptions(object sender, RoutedEventArgs e) => StartupOptions.IsOpen = !StartupOptions.IsOpen;
    private void ToggleLogin(object sender, RoutedEventArgs e)
    {
        if (!CanEdit) return;
        try
        {
            if (!SaveConfiguration()) { LoginCheck.IsChecked = StartupService.IsRegistered(); return; }
            var immediate = StartupService.Register(LoginCheck.IsChecked == true);
            StatusText.Text = LoginCheck.IsChecked != true ? "Avvio automatico disattivato. Puoi usare Avvia adesso."
                : immediate ? "La sequenza partirà appena accedi a Windows, prima delle altre app di avvio."
                : "La sequenza partirà al prossimo accesso a Windows, insieme alle altre app di avvio.";
        }
        catch (Exception ex) { StatusText.Text = "Non riesco a cambiare l’avvio automatico. " + ex.Message; LoginCheck.IsChecked = StartupService.IsRegistered(); }
    }
    public async void StartAtLogin()
    {
        if (loadFailed || closing) return;
        loginStart = true;
        // Known entries first: a quick check that often wins the race against Windows opening them.
        EnforceRules();
        // The apps start right away. The check of Windows startup entries (registry, folders and the
        // whole Task Scheduler) is slow while the PC is still signing in, so it runs afterwards:
        // at the end of the sequence, or after one minute if the sequence contains long waits.
        var sequence = RunSequence();
        // Apps such as Discord re-add their entry a few seconds after starting: leave them time to do it.
        await Task.WhenAll(Task.WhenAny(sequence, Task.Delay(TimeSpan.FromMinutes(1))), Task.Delay(TimeSpan.FromSeconds(45)));
        if (closing) return;
        EnforceRules();
        await RefreshCatalogAsync();
        var returned = ReturnedToWindows();
        if (returned.Length > 0) NotifyProblem?.Invoke(returned);
        await sequence;
    }

    // Apps such as Discord re-add their own Windows startup entry when their "open at startup"
    // option is on. Windows then opens them by itself, late and outside the sequence.
    private string ReturnedToWindows()
    {
        var names = items.Where(x => x.Enabled && x.Health.Contains("Avvio Windows riattivato")).Select(x => x.Name).ToList();
        return names.Count == 0 ? "" : string.Join(", ", names) + (names.Count == 1 ? " si è riaggiunta" : " si sono riaggiunte")
            + " all’avvio di Windows e parte da sola, dopo le altre app e fuori dalla sequenza. Disattiva l’avvio automatico nelle impostazioni dell’app"
            + (names.Any(x => x.Contains("Discord", StringComparison.OrdinalIgnoreCase)) ? " (Discord: Impostazioni → Impostazioni di Windows → Apri Discord)" : "")
            + ", poi premi Disattiva avvio nella pagina Avvio di Windows.";
    }
    private void OpenStartupSettings(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true }); }
        catch (Exception ex) { StatusText.Text = "Non riesco ad aprire le impostazioni di Windows. " + ex.Message; }
    }
    private void ShowSequence(object sender, RoutedEventArgs e) => ShowPage(SequencePage);
    private void ShowWindows(object sender, RoutedEventArgs e) => ShowPage(WindowsPage);
    private void ShowUpdates(object sender, RoutedEventArgs e) => ShowPage(UpdatesPage);
    private void ShowPage(Grid? page)
    {
        if (SequencePage == null || WindowsPage == null || UpdatesPage == null || page == null) return;
        SequencePage.Visibility = page == SequencePage ? Visibility.Visible : Visibility.Collapsed;
        WindowsPage.Visibility = page == WindowsPage ? Visibility.Visible : Visibility.Collapsed;
        UpdatesPage.Visibility = page == UpdatesPage ? Visibility.Visible : Visibility.Collapsed;
        StatusText.Visibility = page == UpdatesPage ? Visibility.Collapsed : Visibility.Visible;
    }
    private async void CheckUpdates(object sender, RoutedEventArgs e)
    {
        if (updateBusy) return;
        updateBusy = true;
        CheckUpdateButton.IsEnabled = false;
        availableUpdate = null;
        UpdateControls();
        UpdateStatus.Text = "Cerco una nuova versione…";
        try
        {
            var notesUnavailable = false;
            try { Changelog.Text = await updates.LoadChangelogAsync(); }
            catch { notesUnavailable = true; }
            if (!updates.IsInstalled)
            {
                UpdateStatus.Text = "Questa è una copia di sviluppo. Per ricevere aggiornamenti automatici usa la versione installata.";
                if (notesUnavailable) UpdateStatus.Text += " Non riesco a scaricare le novità.";
                return;
            }
            availableUpdate = await updates.CheckAsync();
            UpdateStatus.Text = availableUpdate == null ? "AppAvvio è aggiornato." : $"È disponibile la versione {availableUpdate.TargetFullRelease.Version}.";
            if (notesUnavailable) UpdateStatus.Text += " Le novità non sono disponibili al momento.";
        }
        catch (Exception ex) { UpdateStatus.Text = "Non riesco a controllare gli aggiornamenti. Riprova più tardi."; UpdateStatus.ToolTip = ex.Message; }
        finally { updateBusy = false; CheckUpdateButton.IsEnabled = true; UpdateControls(); }
    }
    private async void InstallUpdate(object sender, RoutedEventArgs e)
    {
        if (updateBusy || running != null || availableUpdate == null || !SaveConfiguration()) return;
        updateBusy = true;
        CheckUpdateButton.IsEnabled = false;
        UpdateControls();
        DownloadProgress.Visibility = Visibility.Visible;
        var progress = new Progress<int>(value => { DownloadProgress.Value = value; UpdateStatus.Text = $"Scarico e verifico l’aggiornamento… {value}%"; });
        try
        {
            await updates.DownloadAsync(availableUpdate, value => ((IProgress<int>)progress).Report(value));
            UpdateStatus.Text = "Installazione e riavvio in corso…";
            updateBusy = false;
            updates.ApplyAndRestart(availableUpdate);
        }
        catch (Exception ex) { UpdateStatus.Text = "Aggiornamento non completato. Puoi riprovare."; UpdateStatus.ToolTip = ex.Message; }
        finally { updateBusy = false; CheckUpdateButton.IsEnabled = true; DownloadProgress.Visibility = Visibility.Collapsed; UpdateControls(); }
    }
}
