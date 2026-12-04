using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Velopack;
using Velopack.Sources;

namespace AppAvvio;

// Updates and release notes come from github.com links that are not the REST API (api.github.com): without a token the
// API allows 60 requests an hour per IP address, shared by every PC behind the same router.
// - the package: Velopack reads the files of the latest release (releases/latest/download/releases.win.json);
//   releases are packed with --delta None, so there is never a delta that needs the release before it;
// - the notes: the public feed releases.atom (the latest 10 releases; drafts are not in it, pre-releases would be).
public sealed class UpdateService
{
    public const string Repository = "LoLler111/AppAvvio";
    public const string RepositoryUrl = "https://github.com/" + Repository;
    public static string CurrentVersion => typeof(UpdateService).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    private readonly UpdateManager manager;
    public UpdateService(Velopack.Locators.IVelopackLocator? locator = null)
    {
        manager = new UpdateManager(new SimpleWebSource(RepositoryUrl + "/releases/latest/download/"), locator: locator);
    }
    public bool IsInstalled => manager.IsInstalled;
    public Task<UpdateInfo?> CheckAsync() => manager.CheckForUpdatesAsync();
    public Task DownloadAsync(UpdateInfo update, Action<int> progress) => manager.DownloadUpdatesAsync(update, progress);
    public void ApplyAndRestart(UpdateInfo update) => manager.ApplyUpdatesAndRestart(update);

    public async Task<string> LoadChangelogAsync()
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("AppAvvio/" + CurrentVersion);
        var atom = await client.GetStringAsync(RepositoryUrl + "/releases.atom");
        var notes = FormatChangelog(atom);
        Directory.CreateDirectory(SettingsStore.Folder);
        var path = Path.Combine(SettingsStore.Folder, "changelog.txt");
        await File.WriteAllTextAsync(path + ".tmp", notes);
        File.Move(path + ".tmp", path, true);
        return notes;
    }

    public static string FormatChangelog(string atom)
    {
        XNamespace ns = "http://www.w3.org/2005/Atom";
        var feed = XDocument.Parse(atom).Root;
        var notes = (feed?.Elements(ns + "entry") ?? Enumerable.Empty<XElement>()).Select(entry =>
        {
            // <link rel="alternate" href="https://github.com/LoLler111/AppAvvio/releases/tag/v0.6.1"/>
            var link = entry.Elements(ns + "link").Select(x => (string?)x.Attribute("href")).FirstOrDefault(x => x?.Contains("/releases/tag/") == true);
            var tag = link != null ? Uri.UnescapeDataString(link[(link.LastIndexOf('/') + 1)..]) : (string?)entry.Element(ns + "title") ?? "";
            var date = (string?)entry.Element(ns + "updated");
            if (DateTimeOffset.TryParse(date, out var parsed)) date = parsed.ToString("dd/MM/yyyy");
            return $"{tag}  ·  {date}\n\n{HtmlToText((string?)entry.Element(ns + "content") ?? "")}";
        });
        var text = string.Join("\n\n────────────────────────────\n\n", notes);
        return string.IsNullOrWhiteSpace(text) ? "Nessuna versione stabile pubblicata." : text;
    }

    // The feed has the notes as GitHub's HTML: back to plain text that reads like the Markdown they were written in.
    internal static string HtmlToText(string html)
    {
        const RegexOptions options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        var text = Regex.Replace(html, @"\s+", " ");
        text = Regex.Replace(text, @"<h[1-6][^>]*>", "\n\n## ", options);
        text = Regex.Replace(text, @"<li[^>]*>", "\n- ", options);
        text = Regex.Replace(text, @"<br\s*/?>", "\n", options);
        text = Regex.Replace(text, @"</?(?:h[1-6]|p|ul|ol|div|blockquote|pre|table|tr)\b[^>]*>", "\n\n", options);
        text = WebUtility.HtmlDecode(Regex.Replace(text, "<[^>]+>", ""));
        var lines = text.Split('\n').Select(x => Regex.Replace(x, @"\s+", " ").Trim());
        // One empty line between blocks, none between the items of a list.
        return Regex.Replace(string.Join("\n", lines), @"\n{3,}", "\n\n").Trim();
    }
}
