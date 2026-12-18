namespace Multiball.Bot;

/// <summary>
/// Registers the commands for the bot's server (guild commands show up at once; global ones take an hour), and keeps
/// doing it: every 5 minutes until it works (the bot may not be invited yet), then every hour, so a bot that was removed
/// and invited again gets its commands back without a restart. Registering the same commands again changes nothing.
/// </summary>
public sealed class CommandRegistrar(BotOptions options, IDiscordApi discord, ILogger<CommandRegistrar> log) : BackgroundService
{
    internal static readonly TimeSpan RetryEvery = TimeSpan.FromMinutes(5), RefreshEvery = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (!options.Enabled)
        {
            log.LogWarning("Discord is off: set Bot__ApplicationId, Bot__PublicKey, Bot__BotToken and Bot__GuildId");
            return;
        }
        bool? worked = null;
        while (!stop.IsCancellationRequested)
        {
            bool now;
            try
            {
                await discord.RegisterGuildCommandsAsync(options.ApplicationId!, options.GuildId!, Interactions.CommandDefinitions(), stop);
                now = true;
            }
            catch (Exception e) when (e is DiscordRestException or HttpRequestException or TaskCanceledException)
            {
                if (stop.IsCancellationRequested) return;
                now = false;
                // said once per change, not every 5 minutes
                if (worked != false) log.LogError("commands not registered (trying again every 5 minutes): {Error}", e.Message);
            }
            if (now && worked != true) log.LogInformation("commands registered for server {Guild}", options.GuildId);
            worked = now;
            try { await Task.Delay(now ? RefreshEvery : RetryEvery, stop); } catch (TaskCanceledException) { return; }
        }
    }
}
