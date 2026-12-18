using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Multiball.Core;

namespace Multiball.Bot;

/// <summary>What one game's profile is, for the news: its name and table codes (code -> table name).</summary>
public sealed record ProfileSummary(string Id, string Name, IReadOnlyDictionary<string, string> Tables);

/// <summary>The published profiles (the same signed bundle cabinets download), or null when there is none.</summary>
public interface IProfileFeed
{
    Task<(long Serial, IReadOnlyList<ProfileSummary> Profiles)?> ProfilesAsync(CancellationToken ct = default);
}

public sealed class GitHubProfileFeed(BotOptions options) : IProfileFeed
{
    readonly HttpClient _http = MakeClient();

    static HttpClient MakeClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(1) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("multiball-bot");
        return http;
    }

    public async Task<(long Serial, IReadOnlyList<ProfileSummary> Profiles)?> ProfilesAsync(CancellationToken ct = default)
    {
        var feed = $"https://github.com/{options.Repo}/releases/download/profiles";
        var manifest = await _http.GetFromJsonAsync<ProfilesManifest>($"{feed}/{ProfileSigning.ManifestName}", ProfileBundle.Json, ct);
        if (manifest == null) return null;
        var bytes = await _http.GetByteArrayAsync($"{feed}/{ProfileSigning.BundleName}", ct);
        // only what the release key signed is news: a bundle swapped on GitHub without the key is ignored
        if (!ProfileSigning.Verify(manifest, bytes)) throw new InvalidDataException("the published profiles are not signed with the release key");
        var bundle = ProfileBundle.Parse(Encoding.UTF8.GetString(bytes));
        return (bundle.Serial, ProfileNews.Summaries(bundle));
    }
}

public static class ProfileNews
{
    public static IReadOnlyList<ProfileSummary> Summaries(ProfileBundle b) => b.Profiles.Select(p => new ProfileSummary(p.Id, p.Name,
        p.Tables.GroupBy(t => t.Code, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Name, StringComparer.OrdinalIgnoreCase))).ToList();

    /// <summary>What changed since the bundle remembered: new games, and tables a game gained. Removals are not news.</summary>
    public static (List<ProfileSummary> NewGames, List<(ProfileSummary Game, List<string> Tables)> NewTables) Diff(
        IReadOnlyList<ProfileSummary> now, IReadOnlyDictionary<string, List<string>> before)
    {
        var games = new List<ProfileSummary>();
        var tables = new List<(ProfileSummary, List<string>)>();
        foreach (var p in now)
        {
            if (!before.TryGetValue(p.Id, out var had)) { games.Add(p); continue; }
            var old = new HashSet<string>(had, StringComparer.OrdinalIgnoreCase);
            var added = p.Tables.Where(t => !old.Contains(t.Key)).Select(t => t.Value).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            if (added.Count > 0) tables.Add((p, added));
        }
        return (games, tables);
    }

    /// <summary>The post: one line per game, the new tables named (up to 10 each). Null when nothing is news.</summary>
    public static JsonObject? Post(List<ProfileSummary> newGames, List<(ProfileSummary Game, List<string> Tables)> newTables)
    {
        if (newGames.Count == 0 && newTables.Count == 0) return null;
        var sb = new StringBuilder("🧩 **New in Multiball Launcher's game profiles**");
        foreach (var g in newGames)
            sb.Append($"\n• **{g.Name}** can now be added from a profile{(g.Tables.Count > 0 ? $" ({g.Tables.Count} tables)" : "")}.");
        foreach (var (g, t) in newTables)
        {
            sb.Append($"\n• **{g.Name}**: {t.Count} new table{(t.Count == 1 ? "" : "s")}: {string.Join(", ", t.Take(10))}");
            if (t.Count > 10) sb.Append($" and {t.Count - 10} more");
        }
        sb.Append("\nCabinets get them by themselves; new tables show up in that game's list.");
        var text = sb.ToString();
        if (text.Length > 1900) text = text[..1890] + "…";
        return new JsonObject { ["content"] = text, ["allowed_mentions"] = new JsonObject { ["parse"] = new JsonArray() } };
    }

    /// <summary>What to remember: each game's table codes.</summary>
    public static Dictionary<string, List<string>> Remember(IReadOnlyList<ProfileSummary> now) =>
        now.ToDictionary(p => p.Id, p => p.Tables.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList(), StringComparer.OrdinalIgnoreCase);
}
