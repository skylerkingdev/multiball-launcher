using Multiball.Bot;

// The Multiball Discord bot: /multiball get (the setup link), and posts in one info channel (set with
// /multiball-admin channel) for each new release and for new games and tables in the game profiles.
// Discord calls POST /interactions (no gateway connection); see docs/discord-bot-plan.md and deploy/bot/.
var builder = WebApplication.CreateBuilder(args);
var options = BotOptions.From(builder.Configuration);
builder.Services.AddSingleton(options);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<LatestRelease>();
builder.Services.AddSingleton<StateStore>();
builder.Services.AddSingleton<IReleaseFeed, GitHubReleaseFeed>();
builder.Services.AddSingleton<IProfileFeed, GitHubProfileFeed>();
builder.Services.AddSingleton<IDiscordApi, DiscordRestApi>();
builder.Services.AddHostedService<ReleaseWatcher>();

var app = builder.Build();
app.MapGet("/health", () => Results.Text("ok"));
app.MapInteractions();

if (args.Contains("--healthcheck"))
{
    // the container's health check: the bot answers on its port
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
    try { return (await http.GetAsync("http://localhost:8080/health")).IsSuccessStatusCode ? 0 : 1; }
    catch (HttpRequestException) { return 1; }
}

if (options.Enabled)
{
    // the commands, for the one server the bot is in (guild commands show up at once, global ones take an hour)
    try
    {
        await app.Services.GetRequiredService<IDiscordApi>().RegisterGuildCommandsAsync(options.ApplicationId!, options.GuildId!, Interactions.CommandDefinitions());
        app.Logger.LogInformation("commands registered for server {Guild}", options.GuildId);
    }
    catch (Exception e) when (e is DiscordRestException or HttpRequestException)
    {
        app.Logger.LogError("commands not registered: {Error}", e.Message);
    }
}
else app.Logger.LogWarning("Discord is off: set Bot__ApplicationId, Bot__PublicKey, Bot__BotToken and Bot__GuildId");

await app.RunAsync();
return 0;
