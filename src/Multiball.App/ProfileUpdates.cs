using System.Net.Http.Headers;
using System.Text.Json;
using Multiball.Core;

namespace Multiball.App;

/// <summary>
/// The game profiles a cabinet knows: the ones built into this version (profiles\ next to the exe), or newer ones
/// downloaded from the profiles feed (signed with the release key, kept in the data folder's profiles\). Checked with
/// the update check (first after 2.5 minutes, then every 6 hours, or on Check now); a newer bundle is applied on the
/// main thread: games that follow a profile get its new tables, and its launch setup while theirs is unchanged.
/// </summary>
static class ProfileUpdates
{
    public const string GitHubFeed = "https://github.com/skylerkingdev/multiball-launcher/releases/download/profiles";
    const double FirstCheckSeconds = 150, CheckEverySeconds = 6 * 3600;

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(2) };
    static DataFolder _folder = null!;
    static AppSettings _settings = null!;
    static double _nextCheck = FirstCheckSeconds;
    static Task? _work;
    static volatile ProfileBundle? _arrived;

    /// <summary>The newest profiles this cabinet has (built in or downloaded).</summary>
    public static ProfileBundle Current { get; private set; } = new();
    public static string? Message { get; private set; }

    static string CacheDir => Path.Combine(_folder.Root, "profiles");

    public static void Init(DataFolder folder, AppSettings settings)
    {
        _folder = folder;
        _settings = settings;
        // Built in: inside the exe (a published build), or next to it (0.9.11 kept them there).
        try
        {
            using var res = typeof(ProfileUpdates).Assembly.GetManifestResourceStream(ProfileSigning.BundleName);
            var builtIn = Path.Combine(AppContext.BaseDirectory, "profiles", ProfileSigning.BundleName);
            if (res != null) Current = ProfileBundle.Parse(new StreamReader(res).ReadToEnd());
            else if (File.Exists(builtIn)) Current = ProfileBundle.Parse(File.ReadAllText(builtIn));
        }
        catch (JsonException e) { Log.Warn($"profiles: the built-in ones are unreadable: {e.Message}"); }
        // A downloaded bundle is trusted only with its signature (the data folder is not as safe as the app folder).
        if (ReadSigned(File.Exists(Path.Combine(CacheDir, ProfileSigning.ManifestName)) ? File.ReadAllText(Path.Combine(CacheDir, ProfileSigning.ManifestName)) : null,
                File.Exists(Path.Combine(CacheDir, ProfileSigning.BundleName)) ? File.ReadAllBytes(Path.Combine(CacheDir, ProfileSigning.BundleName)) : null) is { } cached
            && cached.Serial > Current.Serial)
            Current = cached;
        Log.Info($"profiles: {Current.Serial} ({string.Join(", ", Current.Profiles.Select(p => p.Id))})");
    }

    static ProfileBundle? ReadSigned(string? manifestJson, byte[]? bytes)
    {
        if (manifestJson == null || bytes == null) return null;
        try
        {
            var m = JsonSerializer.Deserialize<ProfilesManifest>(manifestJson, ProfileBundle.Json);
            if (m == null || !ProfileSigning.Verify(m, bytes)) return null;
            var b = ProfileBundle.Parse(System.Text.Encoding.UTF8.GetString(bytes));
            return b.Serial == m.Serial ? b : null;
        }
        catch (JsonException) { return null; }
    }

    public static void CheckSoon(double now) => _nextCheck = now;

    /// <summary>Every frame on the wheel: starts a check when due; returns a newer bundle once, to apply.</summary>
    public static ProfileBundle? Tick(double now)
    {
        if (now >= _nextCheck && _work is null or { IsCompleted: true } && !_settings.UpdateRing.Equals("off", StringComparison.OrdinalIgnoreCase))
        {
            _nextCheck = now + CheckEverySeconds;
            _work = Task.Run(CheckAsync);
        }
        var b = _arrived;
        if (b == null) return null;
        _arrived = null;
        Current = b;
        return b;
    }

    static async Task CheckAsync()
    {
        try
        {
            var feed = _settings.ProfilesFeed.TrimEnd('/', '\\');
            var manifestJson = System.Text.Encoding.UTF8.GetString(await Read($"{feed}/{ProfileSigning.ManifestName}"));
            var m = JsonSerializer.Deserialize<ProfilesManifest>(manifestJson, ProfileBundle.Json);
            if (m == null || m.Serial <= Current.Serial) { Message = $"Profiles up to date ({Current.Serial})"; return; }
            var bytes = await Read($"{feed}/{ProfileSigning.BundleName}");
            if (ReadSigned(manifestJson, bytes) is not { } b)
            {
                Message = "New profiles were found but are not signed with the release key: not used";
                Log.Warn($"profiles: {Message}");
                return;
            }
            Directory.CreateDirectory(CacheDir);
            await File.WriteAllBytesAsync(Path.Combine(CacheDir, ProfileSigning.BundleName), bytes);
            await File.WriteAllTextAsync(Path.Combine(CacheDir, ProfileSigning.ManifestName), manifestJson);
            Message = $"Profiles updated to {b.Serial}";
            Log.Info($"profiles: downloaded {b.Serial}");
            _arrived = b;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or JsonException or TaskCanceledException or UnauthorizedAccessException)
        {
            Message = $"Could not check the profiles: {e.Message}";
            Log.Warn($"profiles: {Message}");
        }
    }

    static async Task<byte[]> Read(string url)
    {
        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return await File.ReadAllBytesAsync(url);
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.UserAgent.Add(new ProductInfoHeaderValue("multiball-launcher", Updater.Current.ToString(3)));
        req.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
        using var resp = await Http.SendAsync(req);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsByteArrayAsync();
    }
}
