using System.Text;
using Multiball.Bot;

namespace Multiball.Tests;

public class BotTests
{
    static Release R(string v, params string[] changes) => new(Version.Parse(v), changes, $"https://example.invalid/v{v}", DateTime.UtcNow);

    [Fact]
    public void ReleaseNotesBulletsUnderWhatChanged()
    {
        var body = "Run it, then open...\r\n\r\n## What changed\r\n- Hold Exit to close games\r\n- Playlist export\r\n\r\n## Assets\r\n- not this";
        Assert.Equal(new[] { "Hold Exit to close games", "Playlist export" }, Releases.Changes(body));
        Assert.Equal(new[] { "a", "b" }, Releases.Changes("- a\n* b\nplain"));
        Assert.Equal(new[] { "only this" }, Releases.Changes("## What changed\n- ## What changed\n- only this")); // a heading made a bullet
        Assert.Equal(new Version(0, 9, 37), Releases.VersionOf("v0.9.37"));
        Assert.Null(Releases.VersionOf("profiles"));
    }

    [Fact]
    public void FirstLookOnlyRemembersThenNewOnesAreDue()
    {
        var all = new[] { R("0.9.36"), R("0.9.37") };
        var (first, mark) = Releases.Due(all, null);
        Assert.Empty(first);
        Assert.Equal(new Version(0, 9, 37), mark);

        var (due, mark2) = Releases.Due(new[] { R("0.9.36"), R("0.9.37"), R("0.9.38"), R("0.9.39") }, "0.9.37");
        Assert.Equal(new[] { "0.9.38", "0.9.39" }, due.Select(r => r.Version.ToString(3)));
        Assert.Equal(new Version(0, 9, 39), mark2);
        var post = Releases.Announcement(due)["content"]!.GetValue<string>();
        Assert.Contains("updated** to 0.9.39", post); // one post for both, under the newest
        Assert.DoesNotContain("0.9.38", post);
    }

    [Fact]
    public void ProfileNewsNamesNewGamesAndTables()
    {
        var before = new Dictionary<string, List<string>> { ["fx"] = new() { "A1", "B2" } };
        var now = new[]
        {
            new ProfileSummary("fx", "Pinball FX", new Dictionary<string, string> { ["A1"] = "Alpha", ["C3"] = "Gamma" }),
            new ProfileSummary("notepad", "Notepad", new Dictionary<string, string>()),
        };
        var (games, tables) = ProfileNews.Diff(now, before);
        Assert.Equal("notepad", Assert.Single(games).Id);
        Assert.Equal(new[] { "Gamma" }, Assert.Single(tables).Tables); // a removed table (B2) is not news
        var text = ProfileNews.Post(games, tables)!["content"]!.GetValue<string>();
        Assert.Contains("**Notepad** can now be added", text);
        Assert.Contains("**Pinball FX**: 1 new table: Gamma", text);
        Assert.Null(ProfileNews.Post(new(), new()));
    }

    [Fact]
    public void DiscordSignatureIsChecked()
    {
        var gen = new Org.BouncyCastle.Crypto.Generators.Ed25519KeyPairGenerator();
        gen.Init(new Org.BouncyCastle.Crypto.Parameters.Ed25519KeyGenerationParameters(new Org.BouncyCastle.Security.SecureRandom()));
        var pair = gen.GenerateKeyPair();
        var pub = Convert.ToHexString(((Org.BouncyCastle.Crypto.Parameters.Ed25519PublicKeyParameters)pair.Public).GetEncoded());
        var now = DateTime.UtcNow;
        var ts = new DateTimeOffset(now).ToUnixTimeSeconds().ToString();
        var body = Encoding.UTF8.GetBytes("{\"type\":1}");
        var signer = new Org.BouncyCastle.Crypto.Signers.Ed25519Signer();
        signer.Init(true, pair.Private);
        var msg = Encoding.UTF8.GetBytes(ts).Concat(body).ToArray();
        signer.BlockUpdate(msg, 0, msg.Length);
        var sig = Convert.ToHexString(signer.GenerateSignature());

        Assert.True(Interactions.Verify(pub, sig, ts, body, now));
        Assert.False(Interactions.Verify(pub, sig, ts, Encoding.UTF8.GetBytes("{\"type\":2}"), now));
        Assert.False(Interactions.Verify(pub, sig, ts, body, now.AddMinutes(10))); // stale
    }

    [Fact]
    public async Task InfoChannelIsRemembered()
    {
        var dir = Directory.CreateTempSubdirectory("mb-bot-");
        try
        {
            var options = new BotOptions("1", "00", "t", "g", "111", "o/r", Path.Combine(dir.FullName, "state.json"), TimeSpan.FromMinutes(15));
            var store = new StateStore(options);
            var discord = new FakeDiscord();
            Assert.Equal("111", await store.ChannelAsync());
            Assert.Contains("<#222>", await Interactions.SetChannelAsync(store, options, "222", discord, default));
            Assert.Equal("222", await store.ChannelAsync());
            Assert.Equal(new[] { "222" }, discord.Posts); // the guide card, once
            await Interactions.SetChannelAsync(store, options, "222", discord, default);
            Assert.Single(discord.Posts);                  // not again in the same channel
            Assert.Contains("<#222>", await Interactions.SetChannelAsync(store, options, null, discord, default));

            // a channel the bot may not post in is refused, and nothing changes
            discord.Refuse = "333";
            Assert.Contains("can't post", await Interactions.SetChannelAsync(store, options, "333", discord, default));
            Assert.Equal("222", await store.ChannelAsync());
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void The_guide_card_names_no_version()
    {
        // the card is posted once and stays in the channel: a version in it would be wrong after the next release
        var options = new BotOptions("1", "00", "t", "g", "111", "o/r", "state.json", TimeSpan.FromMinutes(15));
        var text = Interactions.Guide(options)["embeds"]![0]!["description"]!.GetValue<string>();
        Assert.Contains($"[Windows setup](<{options.SetupUrl}>) and three steps", text);
        Assert.DoesNotMatch(@"\d+\.\d+", text.Replace(options.SetupUrl, ""));
    }

    sealed class FakeDiscord : IDiscordApi
    {
        public List<string> Posts { get; } = new();
        public string? Refuse { get; set; }

        public Task<string> PostMessageAsync(string channelId, System.Text.Json.Nodes.JsonObject message, CancellationToken ct = default)
        {
            if (channelId == Refuse) throw new DiscordRestException(System.Net.HttpStatusCode.Forbidden, "Missing Access");
            Posts.Add(channelId);
            return Task.FromResult("1");
        }

        public Task RegisterGuildCommandsAsync(string applicationId, string guildId, System.Text.Json.Nodes.JsonArray commands, CancellationToken ct = default) => Task.CompletedTask;
    }
}
