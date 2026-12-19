using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Multiball.Bot;

/// <summary>The few Discord REST calls the bot makes. Faked in tests.</summary>
public interface IDiscordApi
{
    /// <summary>Posts a message; returns its id.</summary>
    Task<string> PostMessageAsync(string channelId, JsonObject message, CancellationToken ct = default);
    /// <summary>Replaces what a message of the bot's own says (NotFound when the message is gone).</summary>
    Task EditMessageAsync(string channelId, string messageId, JsonObject message, CancellationToken ct = default);
    /// <summary>The newest messages of a channel, newest first, at most 100. Discord returns none when the bot lacks
    /// Read Message History there, and refuses (Forbidden) without View Channel.</summary>
    Task<JsonArray> RecentMessagesAsync(string channelId, CancellationToken ct = default);
    /// <summary>The id of the bot's own user: the author of the messages it posts.</summary>
    Task<string> MyUserIdAsync(CancellationToken ct = default);
    Task RegisterGuildCommandsAsync(string applicationId, string guildId, JsonArray commands, CancellationToken ct = default);
}

public sealed class DiscordRestException(HttpStatusCode status, string body) : Exception($"Discord API returned {(int)status}: {body}")
{
    public HttpStatusCode Status { get; } = status;
}

/// <summary>Discord REST v10 with the bot token. Waits out 429 rate limits (retry_after), up to three attempts.</summary>
public sealed class DiscordRestApi : IDiscordApi
{
    readonly HttpClient _http;

    public DiscordRestApi(BotOptions options)
    {
        _http = new HttpClient { BaseAddress = new Uri("https://discord.com/api/v10/"), Timeout = TimeSpan.FromSeconds(20) };
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bot", options.BotToken);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"DiscordBot (https://github.com/{options.Repo}, 1.0)");
    }

    async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> request, CancellationToken ct)
    {
        for (int attempt = 1; ; attempt++)
        {
            var resp = await _http.SendAsync(request(), ct);
            if (resp.StatusCode != HttpStatusCode.TooManyRequests || attempt == 3)
            {
                if (resp.IsSuccessStatusCode) return resp;
                throw new DiscordRestException(resp.StatusCode, await resp.Content.ReadAsStringAsync(ct));
            }
            var body = await resp.Content.ReadFromJsonAsync<JsonObject>(cancellationToken: ct);
            var wait = body?["retry_after"]?.GetValue<double>() ?? 1.0;
            await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(wait, 0.1, 30)), ct);
        }
    }

    public async Task<string> PostMessageAsync(string channelId, JsonObject message, CancellationToken ct = default)
    {
        var resp = await SendAsync(() => new HttpRequestMessage(HttpMethod.Post, $"channels/{channelId}/messages") { Content = JsonContent.Create(message) }, ct);
        var body = await resp.Content.ReadFromJsonAsync<JsonObject>(cancellationToken: ct);
        return body!["id"]!.GetValue<string>();
    }

    public async Task EditMessageAsync(string channelId, string messageId, JsonObject message, CancellationToken ct = default) =>
        await SendAsync(() => new HttpRequestMessage(HttpMethod.Patch, $"channels/{channelId}/messages/{messageId}") { Content = JsonContent.Create(message) }, ct);

    public async Task<JsonArray> RecentMessagesAsync(string channelId, CancellationToken ct = default)
    {
        var resp = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, $"channels/{channelId}/messages?limit=100"), ct);
        return await resp.Content.ReadFromJsonAsync<JsonArray>(cancellationToken: ct) ?? new JsonArray();
    }

    public async Task<string> MyUserIdAsync(CancellationToken ct = default)
    {
        var resp = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, "users/@me"), ct);
        var body = await resp.Content.ReadFromJsonAsync<JsonObject>(cancellationToken: ct);
        return body!["id"]!.GetValue<string>();
    }

    public async Task RegisterGuildCommandsAsync(string applicationId, string guildId, JsonArray commands, CancellationToken ct = default) =>
        await SendAsync(() => new HttpRequestMessage(HttpMethod.Put, $"applications/{applicationId}/guilds/{guildId}/commands") { Content = JsonContent.Create(commands) }, ct);
}
