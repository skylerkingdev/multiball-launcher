namespace Multiball.Bot;

/// <summary>
/// The bot's settings, from environment variables (Bot__ApplicationId and so on; the container's .env, never the repo).
/// Discord is on only when the application id, public key, bot token and server (guild) id are all set.
/// </summary>
public sealed record BotOptions(
    string? ApplicationId, string? PublicKey, string? BotToken, string? GuildId, string? ChannelId,
    string Repo, string StateFile, TimeSpan CheckEvery)
{
    public bool Enabled => !string.IsNullOrWhiteSpace(ApplicationId) && !string.IsNullOrWhiteSpace(PublicKey)
                           && !string.IsNullOrWhiteSpace(BotToken) && !string.IsNullOrWhiteSpace(GuildId);

    /// <summary>The setup's download: GitHub's "latest" link, so it is never out of date.</summary>
    public string SetupUrl => $"https://github.com/{Repo}/releases/latest/download/MultiballLauncherSetup.exe";

    static string? N(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    public static BotOptions From(IConfiguration c) => new(
        N(c["Bot:ApplicationId"]), N(c["Bot:PublicKey"]), N(c["Bot:BotToken"]), N(c["Bot:GuildId"]), N(c["Bot:ChannelId"]),
        N(c["Bot:Repo"]) ?? "skylerkingdev/multiball-launcher",
        N(c["Bot:StateFile"]) ?? Path.Combine(AppContext.BaseDirectory, "data", "bot-state.json"),
        TimeSpan.FromMinutes(Math.Clamp(c.GetValue("Bot:CheckMinutes", 15), 1, 24 * 60)));
}
