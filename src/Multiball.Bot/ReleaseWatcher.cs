namespace Multiball.Bot;

/// <summary>The newest release the bot knows of (for /multiball get), kept by the watcher.</summary>
public sealed class LatestRelease
{
    public volatile Release? Current;
}

/// <summary>The bot's state file, read and written under one lock (the watcher and /multiball-admin both change it).</summary>
public sealed class StateStore(BotOptions options)
{
    readonly SemaphoreSlim _lock = new(1, 1);

    public async Task<T> UseAsync<T>(Func<BotState, Task<T>> use, CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try { return await use(BotState.Load(options.StateFile)); }
        finally { _lock.Release(); }
    }

    public void Save(BotState s) => s.Save(options.StateFile);

    /// <summary>The info channel: the one set in Discord, else the configured one.</summary>
    public Task<string?> ChannelAsync(CancellationToken ct = default) => UseAsync(s => Task.FromResult(s.ChannelId ?? options.ChannelId), ct);
}

/// <summary>
/// Every few minutes: posts each new release once in the info channel, and what is new in the game profiles. Each post
/// is remembered right after it succeeds, so a failure part way never posts one twice; the next check retries the rest.
/// The first look at either only remembers where things are, so joining a server never floods it with old news.
/// </summary>
public sealed class ReleaseWatcher(BotOptions options, IReleaseFeed feed, IProfileFeed profiles, IDiscordApi discord,
    LatestRelease latest, StateStore store, ILogger<ReleaseWatcher> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            foreach (var check in new Func<CancellationToken, Task>[] { CheckGuideAsync, CheckReleasesAsync, CheckProfilesAsync })
            {
                try { await check(stop); }
                catch (Exception e) when (e is HttpRequestException or DiscordRestException or TaskCanceledException
                                              or System.Text.Json.JsonException or IOException or InvalidDataException)
                {
                    if (stop.IsCancellationRequested) return;
                    log.LogWarning("check failed: {Error}", e.Message);
                }
            }
            try { await Task.Delay(options.CheckEvery, stop); } catch (TaskCanceledException) { break; }
        }
    }

    bool CanPost(BotState s) => options.Enabled && (s.ChannelId ?? options.ChannelId) != null;

    /// <summary>The "How Multiball works" card says what this version of the bot says (no Discord call when it already does).</summary>
    internal async Task CheckGuideAsync(CancellationToken ct)
    {
        if (await Interactions.KeepGuideCurrentAsync(store, options, discord, ct) is { } did) log.LogInformation("the guide card was {Done}", did);
    }

    internal async Task CheckReleasesAsync(CancellationToken ct)
    {
        var releases = await feed.ReleasesAsync(ct);
        latest.Current = releases.MaxBy(r => r.Version);
        await store.UseAsync(async state =>
        {
            var (announce, mark) = Releases.Due(releases, state.Announced);
            if (CanPost(state) && announce.Count > 0)
            {
                await discord.PostMessageAsync(state.ChannelId ?? options.ChannelId!, Releases.Announcement(announce), ct);
                state.Announced = announce[^1].Version.ToString(3);
                store.Save(state);
                log.LogInformation("announced {Version}", state.Announced);
            }
            // the first look, or nowhere to post: only remember where things are
            if (mark != null && state.Announced != mark.ToString(3) && (announce.Count == 0 || !CanPost(state)))
            {
                state.Announced = mark.ToString(3);
                store.Save(state);
            }
            return 0;
        }, ct);
    }

    internal async Task CheckProfilesAsync(CancellationToken ct)
    {
        if (await profiles.ProfilesAsync(ct) is not { } now) return;
        await store.UseAsync(async state =>
        {
            if (state.ProfileTables != null && now.Serial <= state.ProfilesSerial) return 0;
            if (state.ProfileTables != null && CanPost(state))
            {
                var (games, tables) = ProfileNews.Diff(now.Profiles, state.ProfileTables);
                if (ProfileNews.Post(games, tables) is { } post)
                {
                    await discord.PostMessageAsync(state.ChannelId ?? options.ChannelId!, post, ct);
                    log.LogInformation("profile news for {Serial}", now.Serial);
                }
            }
            state.ProfilesSerial = now.Serial;
            state.ProfileTables = ProfileNews.Remember(now.Profiles);
            store.Save(state);
            return 0;
        }, ct);
    }
}
