using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace Multiball.Bot;

/// <summary>
/// Discord HTTP interactions: one command, /multiball get. Every request is checked (Ed25519 over the timestamp and the
/// raw body, the timestamp fresh) before it is read. The reply is private (ephemeral) and immediate.
/// </summary>
public static class Interactions
{
    const int Ephemeral = 64;
    internal const int MaxBodyBytes = 64 * 1024;

    public static JsonArray CommandDefinitions() => JsonNode.Parse("""
        [{
          "name": "multiball", "description": "Multiball Launcher, the pinball cabinet frontend", "type": 1, "dm_permission": false,
          "options": [
            { "type": 1, "name": "get", "description": "Download Multiball Launcher and how to set it up (only you see it)" }
          ]
        },
        {
          "name": "multiball-admin", "description": "Multiball bot settings (server managers)", "type": 1, "dm_permission": false,
          "default_member_permissions": "32",
          "options": [
            { "type": 1, "name": "channel", "description": "Where new releases and game news are posted (leave empty to see it)",
              "options": [ { "type": 7, "name": "info", "description": "The info channel", "required": false, "channel_types": [0, 5] } ] }
          ]
        }]
        """)!.AsArray();

    const ulong Administrator = 1UL << 3, ManageGuild = 1UL << 5;

    public static void MapInteractions(this WebApplication app) => app.MapPost("/interactions", HandleAsync);

    static async Task<IResult> HandleAsync(HttpContext ctx, BotOptions options, LatestRelease latest, StateStore store, TimeProvider clock)
    {
        if (!options.Enabled) return Results.NotFound();
        // anyone can call this address: refuse big bodies before buffering them (Discord's are a few KB)
        if (ctx.Request.ContentLength > MaxBodyBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        if (await ReadLimitedAsync(ctx.Request.Body, MaxBodyBytes, ctx.RequestAborted) is not { } body)
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        if (!Verify(options.PublicKey!, ctx.Request.Headers["X-Signature-Ed25519"], ctx.Request.Headers["X-Signature-Timestamp"], body, clock.GetUtcNow().UtcDateTime))
            return Results.Unauthorized();

        var interaction = JsonNode.Parse(body)!;
        var type = interaction["type"]!.GetValue<int>();
        if (type == 1) return Json(new JsonObject { ["type"] = 1 }); // PING: Discord checking the address
        if (type != 2) return Results.BadRequest();
        if (interaction["guild_id"]?.GetValue<string>() != options.GuildId) return Reply("Multiball's bot is not set up for this server.");
        var command = interaction["data"]?["name"]?.GetValue<string>();
        var sub = interaction["data"]?["options"]?[0];
        if (command == "multiball" && sub?["name"]?.GetValue<string>() == "get") return Reply(GetText(options, latest.Current));
        if (command == "multiball-admin" && sub?["name"]?.GetValue<string>() == "channel")
        {
            // Discord hides the command from others, but the permission is checked again here
            var perms = ulong.TryParse(interaction["member"]?["permissions"]?.GetValue<string>(), NumberStyles.None, CultureInfo.InvariantCulture, out var p) ? p : 0;
            if ((perms & (Administrator | ManageGuild)) == 0) return Reply("Only server managers can change this.");
            var picked = sub["options"]?.AsArray().FirstOrDefault(o => o?["name"]?.GetValue<string>() == "info")?["value"]?.GetValue<string>();
            return Reply(await SetChannelAsync(store, options, picked, ctx.RequestAborted));
        }
        return Reply("Unknown command.");
    }

    /// <summary>/multiball-admin channel: shows the info channel, or sets it (remembered in the bot's state).</summary>
    internal static Task<string> SetChannelAsync(StateStore store, BotOptions options, string? picked, CancellationToken ct) =>
        store.UseAsync(state =>
        {
            if (picked == null)
                return Task.FromResult((state.ChannelId ?? options.ChannelId) is { } c
                    ? $"New releases and game news are posted in <#{c}>."
                    : "No info channel yet: pick one with `/multiball-admin channel info:`.");
            state.ChannelId = picked;
            store.Save(state);
            return Task.FromResult($"New releases and game news will be posted in <#{picked}>. " +
                                   "The bot needs View Channel and Send Messages there.");
        }, ct);

    /// <summary>/multiball get: the setup's link and the three steps.</summary>
    internal static string GetText(BotOptions options, Release? latest) =>
        $"**[Download Multiball Launcher{(latest == null ? "" : $" {latest.Version.ToString(3)}")} for Windows](<{options.SetupUrl}>)**\n" +
        "1. Run the setup. Windows may say it protected your PC (the download is not code-signed): **More info**, then **Run anyway**.\n" +
        "2. Open **Multiball Launcher (cabinet)** or **(desktop)** from the Start menu.\n" +
        "3. Add your games in the companion: on a PC it opens in your browser; on a cabinet, open the address the wheel shows on your phone.\n" +
        "It keeps itself up to date.";

    /// <summary>Discord signs timestamp + raw body with the application's Ed25519 key. Timestamps more than 5 minutes off are refused.</summary>
    internal static bool Verify(string publicKeyHex, string? signatureHex, string? timestamp, byte[] body, DateTime now)
    {
        if (string.IsNullOrEmpty(signatureHex) || string.IsNullOrEmpty(timestamp)) return false;
        if (!long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out var unix)) return false;
        if (Math.Abs((now - DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime).TotalMinutes) > 5) return false;
        byte[] signature, key;
        try { signature = Convert.FromHexString(signatureHex); key = Convert.FromHexString(publicKeyHex); }
        catch (FormatException) { return false; }
        if (signature.Length != 64 || key.Length != 32) return false;
        var verifier = new Ed25519Signer();
        verifier.Init(false, new Ed25519PublicKeyParameters(key, 0));
        var ts = Encoding.UTF8.GetBytes(timestamp);
        verifier.BlockUpdate(ts, 0, ts.Length);
        verifier.BlockUpdate(body, 0, body.Length);
        return verifier.VerifySignature(signature);
    }

    static async Task<byte[]?> ReadLimitedAsync(Stream body, int limit, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int n;
        while ((n = await body.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + n > limit) return null;
            buffer.Write(chunk, 0, n);
        }
        return buffer.ToArray();
    }

    static IResult Reply(string text) => Json(new JsonObject
    {
        ["type"] = 4,
        ["data"] = new JsonObject { ["content"] = text, ["flags"] = Ephemeral, ["allowed_mentions"] = new JsonObject { ["parse"] = new JsonArray() } },
    });

    static IResult Json(JsonObject o) => Results.Text(o.ToJsonString(), "application/json");
}
