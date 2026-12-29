using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AppAvvio;

public sealed class AppEditor : Window
{
    public AppEditor(LaunchItem item, Func<LaunchItem, bool> save)
    {
        DarkDialog.Apply(this);
        Title = "Modifica " + item.Name;
        Width = 560; Height = 660; MinWidth = 460; MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new DockPanel { Margin = new Thickness(24) };
        Content = new Border { Background = Background, Child = root };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0,16,0,0) };
        DockPanel.SetDock(buttons, Dock.Bottom); root.Children.Add(buttons);
        var cancel = new Button { Content = "Annulla", IsCancel = true };
        var apply = new Button { Content = "Salva modifiche", IsDefault = true, Style = (Style)FindResource("Primary") };
        buttons.Children.Add(cancel); buttons.Children.Add(apply);
        var panel = new StackPanel(); root.Children.Add(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        panel.Children.Add(new TextBlock { Text = "~/sequenza/modifica", Style = (Style)FindResource("PathLabel") });
        panel.Children.Add(new TextBlock { Text = "Come vuoi avviare questa app?", FontSize = 23, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,4,0,0) });
        TextBox Field(Panel parent, string label, string value)
        {
            parent.Children.Add(new TextBlock { Text = label.ToUpperInvariant(), Style = (Style)FindResource("Caption"), Margin = new Thickness(0,18,0,6) });
            var box = new TextBox { Text = value }; System.Windows.Automation.AutomationProperties.SetName(box, label); parent.Children.Add(box); return box;
        }
        var name = Field(panel, "Nome dell’app", item.Name);
        panel.Children.Add(new TextBlock { Text = "QUANTO DEVE ASPETTARE?", Style = (Style)FindResource("Caption"), Margin = new Thickness(0,18,0,6) });
        var choices = new[] { 0, 10, 30, 60, -1 };
        var labels = new[] { "Subito", "+10 s", "+30 s", "+1 min", "Altro…" };
        var chips = new WrapPanel(); panel.Children.Add(chips);
        System.Windows.Automation.AutomationProperties.SetName(chips, "Attesa prima dell’avvio");
        var selectedChoice = Array.IndexOf(choices, item.DelaySeconds);
        if (selectedChoice < 0) selectedChoice = 4;
        var customPanel = new StackPanel();
        void ShowCustom() => customPanel.Visibility = selectedChoice == 4 ? Visibility.Visible : Visibility.Collapsed;
        for (var i = 0; i < labels.Length; i++)
        {
            var index = i;
            var chip = new RadioButton { Content = labels[i], GroupName = "Delay", Style = (Style)FindResource("Chip"), IsChecked = i == selectedChoice };
            chip.Checked += (_, _) => { selectedChoice = index; ShowCustom(); };
            chips.Children.Add(chip);
        }
        panel.Children.Add(customPanel);
        var seconds = Field(customPanel, "Attesa in secondi (da 0 a 86400)", item.DelaySeconds.ToString());
        ShowCustom();
        panel.Children.Add(new TextBlock { Text = "L’attesa parte dopo l’avvio dell’app precedente. Per la prima app, parte all’inizio della sequenza.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,10,0,0), Foreground = (System.Windows.Media.Brush)FindResource("Muted") });
        var windowAction = item.AfterLaunch;
        // Store apps are opened through Explorer, so their window cannot be told apart.
        if (!System.IO.Path.GetFileName(item.Path).Equals("explorer.exe", StringComparison.OrdinalIgnoreCase))
        {
            panel.Children.Add(new TextBlock { Text = "E LA SUA FINESTRA?", Style = (Style)FindResource("Caption"), Margin = new Thickness(0,18,0,6) });
            var windowChips = new WrapPanel(); panel.Children.Add(windowChips);
            System.Windows.Automation.AutomationProperties.SetName(windowChips, "Finestra dopo l’avvio");
            foreach (var (label, action) in new[] { ("Lasciala aperta", WindowAction.Keep), ("Chiudila", WindowAction.Close), ("Riducila a icona", WindowAction.Minimize) })
            {
                var chip = new RadioButton { Content = label, GroupName = "Window", Style = (Style)FindResource("Chip"), IsChecked = action == windowAction };
                chip.Checked += (_, _) => windowAction = action;
                windowChips.Children.Add(chip);
            }
            panel.Children.Add(new TextBlock { Text = "Per le app che si aprono sempre con la finestra. “Chiudila” equivale a premere la X: usala se l’app resta vicino all’orologio, altrimenti scegli “Riducila a icona”.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,10,0,0), Foreground = (System.Windows.Media.Brush)FindResource("Muted") });
        }
        if (item.Health != "Configurazione OK") panel.Children.Add(new TextBlock { Text = "Da controllare: " + item.Health, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,16,0,0), Foreground = (Brush)FindResource("Coral") });
        var advanced = new StackPanel();
        panel.Children.Add(new Expander { Header = "Dettagli avanzati", Content = advanced, Margin = new Thickness(0,20,0,0) });
        var path = Field(advanced, "File o collegamento da aprire", item.Path);
        var browse = new Button { Content = "Scegli un file…", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0,8,0,0) };
        browse.Click += (_, _) => { var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "App e collegamenti|*.exe;*.lnk;*.appref-ms", DereferenceLinks = false }; if (dialog.ShowDialog(this) == true) path.Text = dialog.FileName; };
        advanced.Children.Add(browse);
        var arguments = Field(advanced, "Opzioni di avvio (facoltative)", item.Arguments);
        var directory = Field(advanced, "Cartella di lavoro (facoltativa)", item.WorkingDirectory);
        if (item.OriginalStartup != null) advanced.Children.Add(new TextBlock { Text = "Avvio originale conservato: " + item.OriginalStartup.Description, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,12,0,0), Style = (Style)FindResource("MonoText") });
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("Coral"), Margin = new Thickness(0,12,0,0) }; panel.Children.Add(error);
        apply.Click += (_, _) =>
        {
            var value = choices[selectedChoice];
            if (value < 0 && !int.TryParse(seconds.Text, out value) || value < 0 || value > 86400) { error.Text = "Inserisci un’attesa da 0 a 86400 secondi."; return; }
            if (string.IsNullOrWhiteSpace(name.Text) || string.IsNullOrWhiteSpace(path.Text)) { error.Text = "Inserisci il nome e scegli il file dell’app."; return; }
            var edited = new LaunchItem { Name = name.Text.Trim(), Path = path.Text.Trim(), DelaySeconds = value, Arguments = arguments.Text, WorkingDirectory = directory.Text.Trim(), Enabled = item.Enabled, OriginalStartup = item.OriginalStartup, AfterLaunch = windowAction };
            if (save(edited)) DialogResult = true;
            else error.Text = "Non riesco a salvare. Le modifiche precedenti sono state conservate. Riprova o annulla.";
        };
    }
}

public sealed record AvailableApp(string Name, string Path)
{
    public System.Windows.Media.ImageSource? Icon => AppIcons.Get(Path);
}

public static class AppDiscovery
{
    public static List<AvailableApp> Read()
    {
        var apps = new List<AvailableApp>();
        foreach (var folder in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms })
        {
            var root = Environment.GetFolderPath(folder);
            if (!Directory.Exists(root)) continue;
            try
            {
                var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
                foreach (var path in Directory.EnumerateFiles(root, "*", options).Where(p => Path.GetExtension(p).ToLowerInvariant() is ".lnk" or ".appref-ms"))
                    apps.Add(new AvailableApp(Path.GetFileNameWithoutExtension(path), path));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return apps.DistinctBy(x => x.Path, StringComparer.OrdinalIgnoreCase).OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}

public sealed class AppPicker : Window
{
    public List<AvailableApp> Selected { get; private set; } = [];
    public AppPicker(IEnumerable<AvailableApp>? initialApps = null)
    {
        DarkDialog.Apply(this);
        Title = "Aggiungi le tue app"; Width = 560; Height = 620; MinWidth = 440; MinHeight = 440; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new DockPanel { Margin = new Thickness(24) }; Content = new Border { Background = Background, Child = root };
        var heading = new StackPanel(); DockPanel.SetDock(heading, Dock.Top); root.Children.Add(heading);
        heading.Children.Add(new TextBlock { Text = "~/sequenza/aggiungi", Style = (Style)FindResource("PathLabel") });
        heading.Children.Add(new TextBlock { Text = "Quali app usi ogni giorno?", FontSize = 24, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0,4,0,0) });
        heading.Children.Add(new TextBlock { Text = "Scegli tra i collegamenti del menu Start oppure cerca un file.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,8,0,16), Foreground = (Brush)FindResource("Muted") });
        heading.Children.Add(new TextBlock { Text = "CERCA PER NOME", Style = (Style)FindResource("Caption"), Margin = new Thickness(0,0,0,6) });
        var search = new TextBox(); heading.Children.Add(search); System.Windows.Automation.AutomationProperties.SetName(search, "Cerca un’app");
        var status = new TextBlock { Text = "Sto cercando le app…", Margin = new Thickness(0,10,0,10), TextWrapping = TextWrapping.Wrap, Style = (Style)FindResource("MonoText") }; heading.Children.Add(status);
        var buttons = new WrapPanel { Margin = new Thickness(0,16,0,0) }; DockPanel.SetDock(buttons, Dock.Bottom); root.Children.Add(buttons);
        var browse = new Button { Content = "Scegli un file…" }; var cancel = new Button { Content = "Annulla", IsCancel = true }; var add = new Button { Content = "Aggiungi", IsEnabled = false, Style = (Style)FindResource("Primary") };
        buttons.Children.Add(browse); buttons.Children.Add(cancel); buttons.Children.Add(add);
        var list = new ListBox { ItemTemplate = (DataTemplate)FindResource("AvailableAppTemplate"), SelectionMode = SelectionMode.Extended };
        root.Children.Add(new Border { Style = (Style)FindResource("Card"), Child = list });
        List<AvailableApp> all = initialApps?.ToList() ?? [];
        void Filter() { var filtered = all.Where(x => x.Name.Contains(search.Text.Trim(), StringComparison.CurrentCultureIgnoreCase)).ToList(); list.ItemsSource = filtered; status.Text = filtered.Count == 0 ? "Nessuna app trovata. Puoi usare Scegli un file." : $"{filtered.Count} app · usa Ctrl per sceglierne più di una"; }
        search.TextChanged += (_, _) => Filter();
        if (initialApps != null) Filter();
        else Loaded += async (_, _) => { try { all = await Task.Run(AppDiscovery.Read); Filter(); search.Focus(); } catch { status.Text = "Non riesco a leggere il menu Start. Usa Scegli un file."; } };
        list.SelectionChanged += (_, _) => add.IsEnabled = list.SelectedItems.Count > 0;
        void Accept() { if (list.SelectedItems.Count == 0) return; Selected = list.SelectedItems.Cast<AvailableApp>().ToList(); DialogResult = true; }
        add.Click += (_, _) => Accept(); list.MouseDoubleClick += (_, e) => { if (ItemsControl.ContainerFromElement(list, e.OriginalSource as DependencyObject) is ListBoxItem) Accept(); };
        browse.Click += (_, _) => { var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "App e collegamenti|*.exe;*.lnk;*.appref-ms", Multiselect = true, DereferenceLinks = false }; if (dialog.ShowDialog(this) != true) return; Selected = dialog.FileNames.Select(p => new AvailableApp(Path.GetFileNameWithoutExtension(p), p)).ToList(); DialogResult = true; };
    }
}

/// <summary>Shared look of AppAvvio's dialogs: dark ground, Segoe UI and a dark title bar.</summary>
public static class DarkDialog
{
    public static void Apply(Window window)
    {
        window.FontFamily = new FontFamily("Segoe UI"); window.FontSize = 14;
        window.Background = (Brush)window.FindResource("Ground");
        window.Foreground = (Brush)window.FindResource("Ink");
        window.SourceInitialized += (_, _) => WindowTheme.UseDarkTitleBar(window);
    }
}
