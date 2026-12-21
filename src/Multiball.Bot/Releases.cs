using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Multiball.Bot;

/// <summary>A published release: version, what changed (the bullets of its notes), its page.</summary>
public sealed record Release(Version Version, IReadOnlyList<string> Changes, string Url, DateTime PublishedUtc);

/// <summary>Releases from GitHub's public API (no token: 60 requests an hour is plenty at one every 15 minutes).</summary>
public interface IReleaseFeed
{
    Task<IReadOnlyList<Release>> ReleasesAsync(CancellationToken ct = default);
}

public sealed class GitHubReleaseFeed(BotOptions options) : IReleaseFeed
{
    readonly HttpClient _http = MakeClient();

    static HttpClient MakeClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("multiball-bot");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return http;
    }

    sealed record Rel([property: JsonPropertyName("tag_name")] string? TagName, bool Draft, bool Prerelease, string? Body,
        [property: JsonPropertyName("html_url")] string? HtmlUrl, [property: JsonPropertyName("published_at")] DateTime? PublishedAt);

    public async Task<IReadOnlyList<Release>> ReleasesAsync(CancellationToken ct = default)
    {
        var list = await _http.GetFromJsonAsync<List<Rel>>($"https://api.github.com/repos/{options.Repo}/releases?per_page=20", ct) ?? new();
        return list.Where(r => !r.Draft && !r.Prerelease && r.PublishedAt != null && Releases.VersionOf(r.TagName) != null)
            .Select(r => new Release(Releases.VersionOf(r.TagName)!, Releases.Changes(r.Body), r.HtmlUrl ?? "", r.PublishedAt!.Value))
            .OrderBy(r => r.Version).ToList();
    }
}

/// <summary>What the bot remembers between starts (a JSON file on the container's volume).</summary>
public sealed class BotState
{
    /// <summary>The newest release announced (or, at the very first start, the newest there was: nothing old is posted).</summary>
    public string? Announced { get; set; }

    /// <summary>The info channel set with /multiball-admin channel (null: the Bot__ChannelId setting).</summary>
    public string? ChannelId { get; set; }

    /// <summary>The channel the "How Multiball works" card was last posted in (posted again only in a new channel).</summary>
    public string? GuideChannel { get; set; }

    /// <summary>That card's message, and a mark of the text it was given: when the card's text changes with a new
    /// version of the bot, the message is edited (null: posted by a bot that did not remember it yet).</summary>
    public string? GuideMessage { get; set; }
    public string? GuideMark { get; set; }

    /// <summary>The newest profiles bundle looked at, and each game's table codes in it (null until the first look).</summary>
    public long ProfilesSerial { get; set; }
    public Dictionary<string, List<string>>? ProfileTables { get; set; }

    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static BotState Load(string path)
    {
        try { return File.Exists(path) ? JsonSerializer.Deserialize<BotState>(File.ReadAllText(path), Json) ?? new() : new(); }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return new(); }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
        File.Move(tmp, path, overwrite: true);
    }
}

public static class Releases
{
    /// <summary>"v0.9.37" -> 0.9.37; null for anything else.</summary>
    public static Version? VersionOf(string? tag) =>
        tag is { Length: > 1 } && tag[0] is 'v' or 'V' && Version.TryParse(tag[1..], out var v) && v.Build >= 0 ? v : null;

    /// <summary>The bullets under the notes' "What changed" heading (the release page's own list), or every bullet if there is none.</summary>
    public static IReadOnlyList<string> Changes(string? body)
    {
        if (string.IsNullOrWhiteSpace(body)) return Array.Empty<string>();
        var lines = body.Replace("\r", "").Split('\n');
        int start = Array.FindIndex(lines, l => l.TrimStart().StartsWith("## What changed", StringComparison.OrdinalIgnoreCase));
        var from = start >= 0 ? lines.Skip(start + 1).TakeWhile(l => !l.TrimStart().StartsWith("## ")) : lines;
        return from.Select(l => l.Trim()).Where(l => l.StartsWith("- ") || l.StartsWith("* ")).Select(l => l[2..].Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')).ToList();
    }

    /// <summary>
    /// The releases to announce now, oldest first. At the very first start nothing is announced: the newest is only
    /// remembered (returned as the new mark), so joining a server never floods it with old releases.
    /// </summary>
    public static (IReadOnlyList<Release> Announce, Version? Mark) Due(IReadOnlyList<Release> releases, string? announced)
    {
        var newest = releases.MaxBy(r => r.Version);
        if (newest == null) return (Array.Empty<Release>(), null);
        if (announced == null || !Version.TryParse(announced, out var mark)) return (Array.Empty<Release>(), newest.Version);
        var due = releases.Where(r => r.Version > mark).OrderBy(r => r.Version).ToList();
        return (due, due.Count > 0 ? due[^1].Version : mark);
    }

    /// <summary>Discord takes at most 2000 characters in one message.</summary>
    public const int MaxPost = 2000;

    /// <summary>
    /// One short post for the releases due (several in a row are one post, under the newest): the version and when,
    /// what changed (one change in the line, more as a bullet each), that cabinets update themselves, and a link.
    /// Every change is shown. Only when they do not fit in one Discord message does the list stop early, with the
    /// number left out and a link to the release page.
    /// </summary>
    public static JsonObject Announcement(IReadOnlyList<Release> due)
    {
        var r = due.MaxBy(x => x.Version)!;
        var when = r.PublishedUtc.ToString("d MMM yyyy, HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        var changes = due.OrderByDescending(x => x.Version).SelectMany(x => x.Changes).Distinct().ToList();
        static string Sentence(string s) => s.TrimEnd().EndsWith('.') || s.TrimEnd().EndsWith('!') ? s.TrimEnd() : s.TrimEnd() + ".";
        var summary = changes.Count == 1 ? Sentence(changes[0]) : "Fixes and improvements.";
        var sb = new StringBuilder($"🔄 **Multiball Launcher was updated** to {r.Version.ToString(3)} (release of {when} UTC). {summary} ");
        sb.Append($"Cabinets update themselves while the wheel sits idle: nothing to do. [Details](<{r.Url}>)");
        if (changes.Count > 1)
        {
            string Rest(int left) => $"\n• …and {left} more on the [release page](<{r.Url}>)";
            for (int i = 0; i < changes.Count; i++)
            {
                string line = $"\n• {changes[i]}";
                int left = changes.Count - i - 1;
                // It must fit, and so must the line that says what is left out if a later one does not.
                if (sb.Length + line.Length + (left > 0 ? Rest(left).Length : 0) > MaxPost) { sb.Append(Rest(left + 1)); break; }
                sb.Append(line);
            }
        }
        return new JsonObject
        {
            ["content"] = sb.ToString(),
            ["allowed_mentions"] = new JsonObject { ["parse"] = new JsonArray() },
        };
    }
}
