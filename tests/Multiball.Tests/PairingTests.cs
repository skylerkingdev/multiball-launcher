using Multiball.Web;

public class PairingTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "mb-pair-" + Guid.NewGuid().ToString("N"));
    DateTime _now = new(2026, 12, 16, 20, 0, 0, DateTimeKind.Utc);
    string Store => Path.Combine(_dir, "devices.json");

    public PairingTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    Pairing New() => new(Store, () => _now);

    [Fact]
    public void RightCodePairsOnceAndTokenWorks()
    {
        var p = New();
        var code = p.NewCode();
        Assert.Matches("^[0-9]{6}$", code);
        var r = p.Pair($"{code[..3]} {code[3..]}", "Phone", "192.168.1.5");
        Assert.NotNull(r);
        Assert.Equal("Phone", p.Check(r!.Value.Token, "192.168.1.5")!.Name);
        Assert.Null(p.Pair(code, "Second", null)); // a code pairs one device
        Assert.Null(p.Check("wrong", null));
        Assert.Null(p.Check(null, null));
    }

    [Fact]
    public void CodeExpires()
    {
        var p = New();
        var code = p.NewCode();
        _now += Pairing.CodeLifetime + TimeSpan.FromSeconds(1);
        Assert.Null(p.CurrentCode);
        Assert.Null(p.Pair(code, "Phone", null));
    }

    [Fact]
    public void TooManyWrongTriesEndTheCode()
    {
        var p = New();
        var code = p.NewCode();
        var wrong = code == "000000" ? "111111" : "000000";
        for (int i = 0; i < Pairing.MaxWrongTries; i++) Assert.Null(p.Pair(wrong, "x", null));
        Assert.Null(p.Pair(code, "Phone", null));
    }

    [Fact]
    public void DevicesSurviveARestartAndCanBeRemoved()
    {
        var p = New();
        var r = p.Pair(p.NewCode(), "Desktop", null)!.Value;
        Assert.DoesNotContain(r.Token, File.ReadAllText(Store)); // only the hash is stored
        var again = New();
        var d = again.Check(r.Token, null);
        Assert.NotNull(d);
        Assert.True(again.Remove(d!.Id));
        Assert.Null(New().Check(r.Token, null));
    }
}
