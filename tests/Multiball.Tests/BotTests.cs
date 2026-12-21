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
    public void EveryNoteOfAReleaseIsShownUpToDiscordsLimit()
    {
        var six = Enumerable.Range(1, 6).Select(i => $"Change number {i}").ToArray();
        var post = Releases.Announcement(new[] { R("0.9.56", six) })["content"]!.GetValue<string>();
        foreach (var n in six) Assert.Contains($"\n• {n}", post);      // the sixth too
        Assert.DoesNotContain("more", post);

        // Too many to fit: as many as fit, then how many are left out and where to read them.
        var many = Enumerable.Range(1, 60).Select(i => $"Change number {i}: " + new string('x', 60)).ToArray();
        var cut = Releases.Announcement(new[] { R("0.9.57", many) })["content"]!.GetValue<string>();
        Assert.True(cut.Length <= Releases.MaxPost);
        int shown = many.Count(n => cut.Contains($"\n• {n}"));
        Assert.True(shown > 5 && shown < 60);
        Assert.Equal(many.Take(shown), many.Where(n => cut.Contains($"\n• {n}")));
        Assert.EndsWith($"\n• …and {60 - shown} more on the [release page](<https://example.invalid/v0.9.57>)", cut);
        Assert.True(cut.Length + many[shown].Length + 3 > Releases.MaxPost - 80); // it stops at the limit, not before

        // One note too long for a message by itself: nothing of it, only the link.
        var huge = Releases.Announcement(new[] { R("0.9.58", "short", new string('y', 3000)) })["content"]!.GetValue<string>();
        Assert.True(huge.Length <= Releases.MaxPost);
        Assert.Contains("\n• short", huge);
        Assert.EndsWith("…and 1 more on the [release page](<https://example.invalid/v0.9.58>)", huge);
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

    [Fact]
    public async Task The_guide_card_is_edited_when_its_text_changes()
    {
        var dir = Directory.CreateTempSubdirectory("mb-bot-");
        try
        {
            var options = new BotOptions("1", "00", "t", "g", "111", "o/r", Path.Combine(dir.FullName, "state.json"), TimeSpan.FromMinutes(15));
            var store = new StateStore(options);
            var discord = new FakeDiscord();
            string Text(string id) => discord.Messages["222"].Single(m => m["id"]!.GetValue<string>() == id)["embeds"]![0]!["description"]!.GetValue<string>();
            Task<string?> Keep() => Interactions.KeepGuideCurrentAsync(store, options, discord, default);

            Assert.Null(await Keep());                                   // no card was ever posted: nothing to keep
            await Interactions.SetChannelAsync(store, options, "222", discord, default);
            Assert.Null(await Keep());                                   // just posted by this version: it is current
            Assert.Empty(discord.Edits);

            // the card as an older version of the bot left it: other text, and (first) its message not remembered
            var card = discord.Messages["222"].Single();
            var id = card["id"]!.GetValue<string>();
            card["embeds"]![0]!["description"] = "the Windows setup, now 0.9.41 and three steps";
            await store.UseAsync(s => { s.GuideMessage = null; s.GuideMark = null; store.Save(s); return Task.FromResult(0); });
            Assert.Equal("edited", await Keep());                        // found among the channel's messages
            Assert.Equal(new[] { id }, discord.Edits);
            Assert.DoesNotContain("0.9.41", Text(id));
            Assert.Single(discord.Posts);                                // no second post
            Assert.Null(await Keep());                                   // and nothing more to do

            // its text changes with a new version of the bot: the remembered message is edited, without a look round
            await store.UseAsync(s => { s.GuideMark = "older"; store.Save(s); return Task.FromResult(0); });
            discord.NoHistory = true;
            Assert.Equal("edited", await Keep());
            Assert.Equal(new[] { id, id }, discord.Edits);

            // somebody deleted the card: it is posted again, once
            discord.Messages["222"].Clear();
            await store.UseAsync(s => { s.GuideMark = "older"; store.Save(s); return Task.FromResult(0); });
            Assert.Equal("posted again", await Keep());
            Assert.Equal(2, discord.Posts.Count);
            Assert.Null(await Keep());

            // not remembered and the bot may not read the channel: posted again rather than left out of date
            await store.UseAsync(s => { s.GuideMessage = null; s.GuideMark = null; store.Save(s); return Task.FromResult(0); });
            Assert.Equal("posted again", await Keep());
            Assert.Equal(3, discord.Posts.Count);

            // somebody else's message with the same link is not the bot's card
            discord.NoHistory = false;
            discord.Messages["222"].Clear();
            var other = Interactions.Guide(options);
            other["id"] = "900";
            other["author"] = new System.Text.Json.Nodes.JsonObject { ["id"] = "1" }; // not the bot's user, even with the application's id
            discord.Messages["222"].Add(other);
            await store.UseAsync(s => { s.GuideMessage = null; s.GuideMark = null; store.Save(s); return Task.FromResult(0); });
            Assert.Equal("posted again", await Keep());
            Assert.DoesNotContain("900", discord.Edits);
        }
        finally { dir.Delete(true); }
    }

    sealed class FakeDiscord : IDiscordApi
    {
        public List<string> Posts { get; } = new();
        public List<string> Edits { get; } = new();
        public Dictionary<string, List<System.Text.Json.Nodes.JsonObject>> Messages { get; } = new();
        public string? Refuse { get; set; }
        public bool NoHistory { get; set; }
        /// <summary>The bot's user id, as Discord gives it: not the application id of the options ("1").</summary>
        public const string Me = "7001";
        int _next = 100;

        public Task<string> MyUserIdAsync(CancellationToken ct = default) => Task.FromResult(Me);

        public Task<string> PostMessageAsync(string channelId, System.Text.Json.Nodes.JsonObject message, CancellationToken ct = default)
        {
            if (channelId == Refuse) throw new DiscordRestException(System.Net.HttpStatusCode.Forbidden, "Missing Access");
            Posts.Add(channelId);
            var stored = (System.Text.Json.Nodes.JsonObject)message.DeepClone();
            stored["id"] = (++_next).ToString();
            stored["author"] = new System.Text.Json.Nodes.JsonObject { ["id"] = Me }; // written by the bot's own user
            if (!Messages.TryGetValue(channelId, out var list)) Messages[channelId] = list = new();
            list.Insert(0, stored);                                                     // newest first, as Discord lists them
            return Task.FromResult(stored["id"]!.GetValue<string>());
        }

        public Task EditMessageAsync(string channelId, string messageId, System.Text.Json.Nodes.JsonObject message, CancellationToken ct = default)
        {
            var found = Messages.TryGetValue(channelId, out var list) ? list.FirstOrDefault(m => m["id"]!.GetValue<string>() == messageId) : null;
            if (found == null) throw new DiscordRestException(System.Net.HttpStatusCode.NotFound, "Unknown Message");
            Edits.Add(messageId);
            foreach (var (key, value) in message) found[key] = value?.DeepClone();
            return Task.CompletedTask;
        }

        public Task<System.Text.Json.Nodes.JsonArray> RecentMessagesAsync(string channelId, CancellationToken ct = default)
        {
            if (NoHistory) return Task.FromResult(new System.Text.Json.Nodes.JsonArray()); // Discord: no messages without Read Message History
            var list = Messages.TryGetValue(channelId, out var l) ? l : new();
            return Task.FromResult(new System.Text.Json.Nodes.JsonArray(list.Select(m => m.DeepClone()).ToArray()));
        }

        public Task RegisterGuildCommandsAsync(string applicationId, string guildId, System.Text.Json.Nodes.JsonArray commands, CancellationToken ct = default) => Task.CompletedTask;
    }
}
