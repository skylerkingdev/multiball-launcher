using System.IO.Compression;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Multiball.Core;
using Multiball.Platform;

namespace Multiball.App;

/// <summary>
/// Self-updates, the PinBot way. In the background: list the releases of the feed (GitHub Releases of the
/// project, or a folder for tests), pick one by ring, check its release-key signature, download and check the zip,
/// unpack it to app\&lt;version&gt;. Then, once the wheel has been idle for a while (never during a game, a menu, a
/// test launch or waiting file work): record the update as pending, point app\current at it and restart. The new
/// version confirms itself after a minute on the wheel; a crash or freeze before that and the supervisor switches back
/// and refuses that version (see Multiball.Watch). Only an installed copy (running from app\) updates itself.
/// </summary>
static class Updater
{
    public const string GitHubFeed = "https://api.github.com/repos/skylerkingdev/multiball-launcher/releases";
    const double FirstCheckSeconds = 120, CheckEverySeconds = 6 * 3600, IdleSeconds = 120, ConfirmAfterSeconds = 60;
    const string ManifestName = "multiball-release.json";

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(15) };
    /// <summary>A download with no data for this long is given up (and tried again at a later check).</summary>
    static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(60);
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    static DataFolder _folder = null!;
    static AppSettings _settings = null!;
    static string? _appDir;
    static Task? _work;
    static double _nextCheck = FirstCheckSeconds;
    static bool _confirmed;

    public static Version Current { get; } = Norm(typeof(Updater).Assembly.GetName().Version ?? new Version(0, 0, 0));
    /// <summary>A version unpacked in app\ and checked, waiting for an idle wheel.</summary>
    public static volatile string? Ready;
    /// <summary>Asked from the cabinet's Updates menu: install the ready version without waiting for an idle wheel.</summary>
    public static volatile bool InstallNow;
    public static string? Available { get; private set; }
    public static string? Message { get; private set; }
    public static bool Checking => _work is { IsCompleted: false };
    public static bool Installed => _appDir != null;
    /// <summary>This version came with an update and does not work here: the app ends with ExitCodes.Setup.</summary>
    public static bool Unhealthy { get; private set; }

    static Version Norm(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    public static void Init(DataFolder folder, AppSettings settings)
    {
        _folder = folder;
        _settings = settings;
        var appDir = Path.GetFullPath(Commands.AppDir(folder)).TrimEnd('\\') + "\\";
        var here = Path.GetFullPath(AppContext.BaseDirectory);
        _appDir = here.StartsWith(appDir, StringComparison.OrdinalIgnoreCase) ? appDir.TrimEnd('\\') : null;
        var ring = Ring();
        if (_appDir == null) { Message = "Not installed (running from a build folder): no updates"; Log.Info("updates: off, this copy is not installed"); }
        else Log.Info($"updates: ring {ring}{(settings.UpdateFeed != GitHubFeed ? $", feed {settings.UpdateFeed}" : "")}");
    }

    public static string Ring() => _settings.UpdateRing?.ToLowerInvariant() is "early" or "off" ? _settings.UpdateRing.ToLowerInvariant() : "stable";

    /// <summary>
    /// Asks for a check now. A person asking (Check now, on the wheel or in the companion) gets the newest version
    /// whatever the ring: the stable ring's wait is for updates nobody asked for.
    /// </summary>
    public static void CheckSoon(double now, bool asked = false)
    {
        _nextCheck = now;
        if (asked) _asked = true;
    }
    static volatile bool _asked;

    /// <summary>
    /// Seconds before an update can be installed: none are, in the first minute after a start, while this version
    /// checks that it works (installing then would leave no confirmed version to go back to). 0 once that is done.
    /// </summary>
    public static int WaitBeforeInstall(double now) => _confirmed ? 0 : Math.Max(1, (int)Math.Ceiling(ConfirmAfterSeconds - now));

    /// <summary>Every frame on the wheel. True: an update was switched in and the app must restart now.</summary>
    public static bool Tick(double now, Func<double, bool> idleFor)
    {
        if (!_confirmed && now > ConfirmAfterSeconds) { _confirmed = true; Confirm(); if (!Unhealthy) MoveToFixedFolder(); }
        if (Unhealthy) return false;
        if (_appDir == null || Ring() == "off") return false;
        if (_checkRunning && !Checking)
        {
            _checkRunning = false;
            _triedSinceStart = true;
            bool overdue = UpdateRing.OverdueSince(UpdateState.Load(_folder).LastCheckUtc, true, DateTime.UtcNow) != null;
            if (overdue != _overdueSaid) _problemsChanged = true;
        }
        if (Ready == null && !Checking && now >= _nextCheck)
        {
            _checkRunning = true;
            _nextCheck = now + CheckEverySeconds;
            bool early = Ring() == "early" || _asked;
            _asked = false;
            _work = Task.Run(() => CheckAsync(early));
        }
        if (Ready == null || !_confirmed || !(InstallNow || idleFor(IdleSeconds))) return false;
        InstallNow = false;
        return Install();
    }

    // ------------------------------------------------------------------ after a start

    /// <summary>
    /// Once a minute on the wheel went fine: an install from before the fixed folder gets one (see AppFolder), so the
    /// next start and every update after it run from the same path. Files earlier updates set aside go too.
    /// </summary>
    static void MoveToFixedFolder()
    {
        if (_appDir == null) return;
        try
        {
            if (AppFolder.IsLink(_appDir))
            {
                AppFolder.ConvertLink(_appDir);
                Log.Info($"updates: the program now runs from the fixed folder {AppFolder.Current(_appDir)}");
            }
            if (AppFolder.CleanUp(_appDir) is > 0 and var n) Log.Info($"updates: removed {n} file(s) set aside by the last update");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Warn($"updates: fixed program folder not made yet: {e.Message}"); }
    }

    /// <summary>This version is up and fine: an update that installed it is done, and old versions can go.</summary>
    static void Confirm()
    {
        if (_appDir == null) return;
        var state = UpdateState.Load(_folder);
        if (state.Pending is not { } p || p.Version != Current.ToString(3)) return;
        // Not crashing is not enough: the wheel must have drawn. A build that cannot draw (a missing graphics library,
        // say) ends itself, and the supervisor goes back to the version before.
        if (ImageLoader.Made == 0)
        {
            Log.Error($"update to {p.Version}: the wheel drew nothing in {ConfirmAfterSeconds:0} s ({ImageLoader.NotMade} pictures failed): ending, so the supervisor goes back to {p.Previous}");
            Unhealthy = true;
            return;
        }
        state.Pending = null;
        state.LastProblem = null;
        try { state.Save(_folder); } catch (IOException e) { Log.Warn($"update state not saved: {e.Message}"); }
        Log.Info($"update to {p.Version} is working (was {p.Previous})");
        Message = $"Updated to {p.Version} on {p.AtUtc.ToLocalTime():g}";
        // Only this version's folder stays (the source for going back if the next update fails); older ones go. While
        // app\current is still a junction the version before is kept too, as before.
        bool link = AppFolder.IsLink(_appDir);
        foreach (var dir in Directory.GetDirectories(_appDir))
        {
            var name = Path.GetFileName(dir);
            if (name.Equals("current", StringComparison.OrdinalIgnoreCase) || name == p.Version || (link && name == p.Previous)) continue;
            if (!Version.TryParse(name.Replace(".installing", ""), out _)) continue;
            try { Directory.Delete(dir, recursive: true); Log.Info($"removed the old version {name}"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Info($"old version {name} kept for now ({e.Message})"); }
        }
    }

    // ------------------------------------------------------------------ check and download (background)

    sealed record Asset(string Name, [property: JsonPropertyName("browser_download_url")] string Url);
    sealed record Rel([property: JsonPropertyName("tag_name")] string? TagName, bool Draft, bool Prerelease,
        [property: JsonPropertyName("published_at")] DateTime? PublishedAt, List<Asset>? Assets);

    static async Task CheckAsync(bool early)
    {
        try
        {
            var feed = _settings.UpdateFeed;
            List<PublishedRelease> releases;
            if (Directory.Exists(feed)) releases = FolderReleases(feed);
            else if (feed == GitHubFeed) releases = await UpdateRing.ListOrNewest(() => GitHubReleases(feed), NewestRelease, said => Log.Info("updates: " + said));
            else releases = await GitHubReleases(feed);
            var state = UpdateState.Load(_folder);
            state.LastCheckUtc = DateTime.UtcNow;
            state.Save(_folder);
            var newest = releases.Where(r => r.Version > Current).MaxBy(r => r.Version);
            Available = newest?.Version.ToString(3);
            var pick = UpdateRing.Choose(releases, early, DateTime.UtcNow, Current, state.Refused);
            if (pick == null)
            {
                Message = newest == null ? $"Up to date (checked {DateTime.Now:g})"
                    : state.Refused.Contains(newest.Version.ToString(3)) ? $"{newest.Version.ToString(3)} failed here before and is skipped"
                    : $"{newest.Version.ToString(3)} installs after {(newest.PublishedUtc + UpdateRing.StableDelay).ToLocalTime():g} (stable)";
                Log.Info($"updates: {Message}");
                return;
            }
            var version = pick.Version.ToString(3);
            var target = Path.Combine(_appDir!, version);
            if (File.Exists(Path.Combine(target, "multiball.exe")) && File.Exists(Path.Combine(target, "multiball-watch.exe")) && File.Exists(Path.Combine(target, ManifestName)))
            {
                Ready = version; // unpacked and checked before
                Message = $"{version} is ready; it installs when the wheel is idle";
                return;
            }
            Message = $"Downloading {version}…";
            Log.Info($"updates: downloading {version}");
            var manifest = JsonSerializer.Deserialize<ReleaseManifest>(await ReadText(pick.ManifestUrl), Json);
            if (manifest == null || !UpdateSigning.Verify(manifest) || manifest.Version != version)
            {
                Refuse(version, $"{version} is not signed with the release key: not installed");
                return;
            }
            Directory.CreateDirectory(UpdateState.Folder(_folder));
            var zip = Path.Combine(UpdateState.Folder(_folder), $"multiball-{version}.zip");
            await Download(pick.ZipUrl, zip);
            if (!UpdateSigning.Matches(manifest, zip))
            {
                File.Delete(zip);
                Message = $"The download of {version} was damaged; it is tried again later";
                Log.Warn($"updates: {Message}");
                return;
            }
            var temp = target + ".installing";
            if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
            ZipFile.ExtractToDirectory(zip, temp);
            if (!File.Exists(Path.Combine(temp, "multiball.exe")) || !File.Exists(Path.Combine(temp, "multiball-watch.exe")))
            {
                Directory.Delete(temp, recursive: true);
                Refuse(version, $"{version} has no multiball.exe: not installed");
                return;
            }
            File.WriteAllText(Path.Combine(temp, ManifestName), JsonSerializer.Serialize(manifest, Json));
            if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
            Directory.Move(temp, target);
            File.Delete(zip);
            Ready = version;
            Message = $"{version} is ready; it installs when the wheel is idle";
            Log.Info($"updates: {version} downloaded and checked; installs when the wheel is idle");
        }
        catch (Exception e) when (e is HttpRequestException or IOException or JsonException or OperationCanceledException or UnauthorizedAccessException or InvalidDataException)
        {
            Message = e is OperationCanceledException
                ? "Could not check for updates: the download stalled; it is tried again later"
                : $"Could not check for updates: {e.Message}";
            Log.Warn($"updates: {Message}");
        }
    }

    static void Refuse(string version, string why)
    {
        var state = UpdateState.Load(_folder);
        if (!state.Refused.Contains(version)) state.Refused.Add(version);
        state.LastProblem = why;
        state.Save(_folder);
        Message = why;
        Log.Error($"updates: {why}");
    }

    static async Task<List<PublishedRelease>> GitHubReleases(string url)
    {
        using var req = Request(url, "application/vnd.github+json");
        using var resp = await Http.SendAsync(req);
        resp.EnsureSuccessStatusCode();
        var list = await JsonSerializer.DeserializeAsync<List<Rel>>(await resp.Content.ReadAsStreamAsync(), Json) ?? new();
        var result = new List<PublishedRelease>();
        foreach (var r in list)
        {
            if (r.Draft || r.Prerelease || r.PublishedAt is not { } at || UpdateRing.VersionOfTag(r.TagName) is not { } v) continue;
            var manifest = r.Assets?.FirstOrDefault(a => a.Name == ManifestName);
            var zip = r.Assets?.FirstOrDefault(a => a.Name.Equals($"multiball-{v.ToString(3)}.zip", StringComparison.OrdinalIgnoreCase));
            if (manifest != null && zip != null) result.Add(new(v, DateTime.SpecifyKind(at, DateTimeKind.Utc), manifest.Url, zip.Url));
        }
        return result;
    }

    const string GitHubDownloads = "https://github.com/skylerkingdev/multiball-launcher/releases";

    /// <summary>The newest release alone, from its own manifest; published = when that file was put there.</summary>
    static async Task<List<PublishedRelease>> NewestRelease()
    {
        using var req = Request($"{GitHubDownloads}/latest/download/{ManifestName}", "application/octet-stream");
        using var resp = await Http.SendAsync(req);
        resp.EnsureSuccessStatusCode();
        return UpdateRing.Newest(await resp.Content.ReadAsStringAsync(), resp.Content.Headers.LastModified?.UtcDateTime, DateTime.UtcNow, GitHubDownloads);
    }

    static bool _checkRunning, _triedSinceStart, _overdueSaid, _problemsChanged;

    /// <summary>For Problems: since when no check for updates has worked, when that is too long (see UpdateRing.OverdueSince).</summary>
    public static DateTime? OverdueSince()
    {
        var since = _appDir == null || Ring() == "off" ? null
            : UpdateRing.OverdueSince(UpdateState.Load(_folder).LastCheckUtc, _triedSinceStart, DateTime.UtcNow);
        _overdueSaid = since != null;
        return since;
    }

    /// <summary>True once after a check whose outcome Problems does not show yet: the health check is due again.</summary>
    public static bool ProblemsChanged()
    {
        bool changed = _problemsChanged;
        _problemsChanged = false;
        return changed;
    }

    /// <summary>A folder feed (for tests): one subfolder per release with the manifest and the zip; published = manifest time.</summary>
    static List<PublishedRelease> FolderReleases(string folder)
    {
        var result = new List<PublishedRelease>();
        foreach (var dir in Directory.GetDirectories(folder))
        {
            var m = Path.Combine(dir, ManifestName);
            if (!File.Exists(m) || UpdateRing.VersionOfTag(Path.GetFileName(dir)) is not { } v) continue;
            result.Add(new(v, File.GetLastWriteTimeUtc(m), m, Path.Combine(dir, $"multiball-{v.ToString(3)}.zip")));
        }
        return result;
    }

    static HttpRequestMessage Request(string url, string accept)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(accept));
        req.Headers.UserAgent.Add(new ProductInfoHeaderValue("multiball-launcher", Current.ToString(3)));
        return req;
    }

    static async Task<string> ReadText(string url)
    {
        if (File.Exists(url)) return await File.ReadAllTextAsync(url);
        using var req = Request(url, "application/octet-stream");
        using var resp = await Http.SendAsync(req);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStringAsync();
    }

    static async Task Download(string url, string path)
    {
        if (File.Exists(url)) { File.Copy(url, path, overwrite: true); return; }
        // A stalled download gives up once no data has come for a minute (the client's own timeout only covers the
        // headers), however long a slow link takes in all, and leaves no half file behind.
        using var stall = new CancellationTokenSource(StallTimeout);
        var part = path + ".part";
        try
        {
            using var req = Request(url, "application/octet-stream");
            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, stall.Token);
            resp.EnsureSuccessStatusCode();
            await using (var body = await resp.Content.ReadAsStreamAsync(stall.Token))
            await using (var file = File.Create(part))
            {
                var buffer = new byte[1 << 16];
                int n;
                stall.CancelAfter(StallTimeout);
                while ((n = await body.ReadAsync(buffer, stall.Token)) > 0)
                {
                    await file.WriteAsync(buffer.AsMemory(0, n), stall.Token);
                    stall.CancelAfter(StallTimeout); // data came: the minute starts again
                }
            }
            File.Move(part, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(part); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    // ------------------------------------------------------------------ install (main thread, idle wheel)

    static bool Install()
    {
        var version = Ready!;
        Ready = null;
        var target = Path.Combine(_appDir!, version);
        var previous = AppFolder.Active(_appDir!);
        if (!Directory.Exists(target) || previous == null || !Directory.Exists(previous)) { Message = $"{version} or the running version is gone from {_appDir}"; return false; }
        // The data files as this version wrote them, for the supervisor to put back if the new version is rolled back.
        try { DataSnapshot.Take(_folder, version); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error($"updates: could not copy the data files before switching to {version}: {e.Message}");
            Message = $"Could not install {version}: {e.Message}";
            return false;
        }
        var state = UpdateState.Load(_folder);
        state.Pending = new PendingUpdate(version, Path.GetFileName(previous), DateTime.UtcNow);
        try
        {
            state.Save(_folder);
            AppFolder.Activate(_appDir!, target); // app\current now holds the new version's files: same path, so Windows asks nothing again
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Error($"updates: could not switch to {version}: {e.Message}");
            state.Pending = null;
            try { state.Save(_folder); AppFolder.Activate(_appDir!, previous); } catch (Exception back) { Log.Error($"updates: could not switch back to {Path.GetFileName(previous)}: {back.Message}"); }
            Message = $"Could not install {version}: {e.Message}";
            return false;
        }
        Log.Info($"updates: installing {version} (from {Path.GetFileName(previous)}): restarting");
        return true;
    }

    /// <summary>For the Problems page: the last update that failed here and was rolled back or refused.</summary>
    public static (string Text, DateTime? At)? LastProblem()
    {
        var s = UpdateState.Load(_folder);
        return s.LastProblem is { } p ? (p, s.LastCheckUtc) : null;
    }
}
