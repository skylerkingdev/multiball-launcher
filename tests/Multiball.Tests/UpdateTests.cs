using Multiball.Core;
using Xunit;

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
