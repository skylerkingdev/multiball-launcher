using Multiball.Core;

namespace Multiball.Tests;

public class UpdateTests
{
    static readonly DateTime Now = new(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);

    static PublishedRelease R(string v, double hoursAgo) => new(Version.Parse(v), Now.AddHours(-hoursAgo), "m", "z");

    [Fact]
    public void Signed_manifest_verifies_and_tampering_fails()
    {
        var (pem, pub) = UpdateSigning.NewKey();
        var m = UpdateSigning.Sign(pem, "0.9.1", "multiball-0.9.1.zip", 1234, new string('a', 64), ["note"]);
        Assert.True(UpdateSigning.Verify(m, pub));
        Assert.False(UpdateSigning.Verify(m with { Version = "0.9.2" }, pub));
        Assert.False(UpdateSigning.Verify(m with { Size = 1235 }, pub));
        Assert.False(UpdateSigning.Verify(m with { Sha256 = new string('b', 64) }, pub));
        Assert.False(UpdateSigning.Verify(m with { Signature = "not base64!" }, pub));
        var (_, otherPub) = UpdateSigning.NewKey();
        Assert.False(UpdateSigning.Verify(m, otherPub));
        // Notes are for people and not signed.
        Assert.True(UpdateSigning.Verify(m with { Notes = ["other"] }, pub));
    }

    [Fact]
    public async Task The_newest_release_is_asked_for_itself_when_the_list_does_not_answer()
    {
        var listed = new List<PublishedRelease> { R("0.9.2", 1) };
        var newest = new List<PublishedRelease> { R("0.9.3", 1) };
        var said = new List<string>();
        // the list answers: it is used, and the other address is not asked
        Assert.Same(listed, await UpdateRing.ListOrNewest(() => Task.FromResult(listed), () => throw new InvalidOperationException("not asked"), said.Add));
        Assert.Empty(said);
        // the list does not answer (403 when GitHub's hourly limit is used up, or no connection to it)
        Assert.Same(newest, await UpdateRing.ListOrNewest(() => throw new HttpRequestException("403 (rate limit exceeded)"), () => Task.FromResult(newest), said.Add));
        Assert.Contains("403", Assert.Single(said));
        // neither answers: the check fails as before, and is tried again later
        await Assert.ThrowsAsync<HttpRequestException>(() => UpdateRing.ListOrNewest(() => throw new HttpRequestException("a"), () => throw new HttpRequestException("b")));
    }

    [Fact]
    public void The_newest_release_is_read_from_its_own_manifest()
    {
        const string downloads = "https://example.invalid/releases";
        var (pem, _) = UpdateSigning.NewKey();
        var json = System.Text.Json.JsonSerializer.Serialize(UpdateSigning.Sign(pem, "0.9.3", "multiball-0.9.3.zip", 10, new string('a', 64), ["note"]),
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        var r = Assert.Single(UpdateRing.Newest(json, Now.AddHours(-50), Now, downloads));
        Assert.Equal((new Version(0, 9, 3), Now.AddHours(-50)), (r.Version, r.PublishedUtc));
        Assert.Equal($"{downloads}/download/v0.9.3/multiball-release.json", r.ManifestUrl);
        Assert.Equal($"{downloads}/download/v0.9.3/multiball-0.9.3.zip", r.ZipUrl);
        // out for 50 hours: the stable ring takes it
        Assert.Same(r, UpdateRing.Choose(new[] { r }, early: false, Now, new Version(0, 9, 2), []));
        // no time on the file: it counts as published now, so the stable ring waits and early takes it
        var undated = Assert.Single(UpdateRing.Newest(json, null, Now, downloads));
        Assert.Null(UpdateRing.Choose(new[] { undated }, early: false, Now, new Version(0, 9, 2), []));
        Assert.Same(undated, UpdateRing.Choose(new[] { undated }, early: true, Now, new Version(0, 9, 2), []));
        // not a manifest (a sign-in page of a hotel network, say): no release, not an error
        Assert.Empty(UpdateRing.Newest("<html>Sign in</html>", null, Now, downloads));
        Assert.Empty(UpdateRing.Newest("{\"version\":\"latest\"}", null, Now, downloads));
    }

    [Fact]
    public void No_check_for_a_month_is_said_only_once_a_check_has_been_tried_since_the_start()
    {
        var longAgo = Now.AddDays(-31);
        // switched off for a month: nothing has failed yet when the health check runs at the start
        Assert.Null(UpdateRing.OverdueSince(longAgo, triedSinceStart: false, Now));
        // the check after the start did not work either
        Assert.Equal(longAgo, UpdateRing.OverdueSince(longAgo, triedSinceStart: true, Now));
        // it worked (the time is the new one), or it is not long ago, or there never was one (a new install)
        Assert.Null(UpdateRing.OverdueSince(Now, true, Now));
        Assert.Null(UpdateRing.OverdueSince(Now.AddDays(-29), true, Now));
        Assert.Null(UpdateRing.OverdueSince(null, true, Now));
    }

    [Fact]
    public void Built_in_key_is_a_real_key()
    {
        var m = new ReleaseManifest("0.9.1", "x.zip", 1, new string('a', 64), [], Convert.ToBase64String(new byte[64]));
        Assert.False(UpdateSigning.Verify(m)); // parses the built-in key, rejects a fake signature
        Assert.DoesNotContain("@@", UpdateSigning.PublicKey);
    }

    [Fact]
    public void Zip_must_match_the_manifest()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, [1, 2, 3]);
            var (pem, _) = UpdateSigning.NewKey();
            var m = UpdateSigning.Sign(pem, "0.9.1", "z", 3, UpdateSigning.Sha256Of(path), []);
            Assert.True(UpdateSigning.Matches(m, path));
            File.WriteAllBytes(path, [1, 2, 4]);
            Assert.False(UpdateSigning.Matches(m, path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Rings_choose_by_age_and_skip_refused_and_older()
    {
        var current = new Version(0, 9, 0);
        var list = new[] { R("0.8.9", 500), R("0.9.0", 300), R("0.9.1", 72), R("0.9.2", 5) };
        Assert.Equal("0.9.2", UpdateRing.Choose(list, early: true, Now, current, [])!.Version.ToString(3));
        Assert.Equal("0.9.1", UpdateRing.Choose(list, early: false, Now, current, [])!.Version.ToString(3));
        Assert.Equal("0.9.1", UpdateRing.Choose(list, early: true, Now, current, ["0.9.2"])!.Version.ToString(3));
        Assert.Null(UpdateRing.Choose(list, early: false, Now, current, ["0.9.1"]));
        Assert.Null(UpdateRing.Choose(list, early: true, Now, new Version(0, 9, 2), []));
    }

    [Fact]
    public void Tags_are_versions()
    {
        Assert.Equal(new Version(0, 9, 1), UpdateRing.VersionOfTag("v0.9.1"));
        Assert.Null(UpdateRing.VersionOfTag("0.9.1"));
        Assert.Null(UpdateRing.VersionOfTag("v0.9"));
        Assert.Null(UpdateRing.VersionOfTag("v20261217"));
        Assert.Null(UpdateRing.VersionOfTag(null));
    }

    [Fact]
    public void State_round_trips()
    {
        var root = Path.Combine(Path.GetTempPath(), "mb-upd-" + Guid.NewGuid().ToString("N"));
        try
        {
            var f = new DataFolder(root);
            var s = UpdateState.Load(f);
            Assert.Null(s.Pending);
            s.Pending = new PendingUpdate("0.9.1", "0.9.0", Now);
            s.Refused.Add("0.9.2");
            s.Save(f);
            var back = UpdateState.Load(f);
            Assert.Equal("0.9.0", back.Pending!.Previous);
            Assert.Contains("0.9.2", back.Refused);
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
