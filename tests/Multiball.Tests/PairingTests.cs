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

    static string Wrong(string code) => code == "000000" ? "111111" : "000000";

    void BurnNetworkCode(Pairing p)
    {
        var (code, _) = p.RequestCode();
        Assert.NotNull(code);
        for (int i = 0; i < Pairing.MaxWrongTries; i++) Assert.Null(p.Pair(Wrong(code!), "x", null));
        Assert.Null(p.CurrentCode);
    }

    [Fact]
    public void NetworkCodesAreSpacedEvenWithNoCodeShowing()
    {
        var p = New();
        Assert.NotNull(p.RequestCode().Code);
        p.CancelCode();
        var (code, wait) = p.RequestCode();
        Assert.Null(code);
        Assert.Equal(Pairing.NetworkSpacing, wait);
        _now += Pairing.NetworkSpacing;
        Assert.NotNull(p.RequestCode().Code);
    }

    [Fact]
    public void WrongTriesAcrossNetworkCodesDoubleTheWait()
    {
        var p = New();
        var expected = new[] { 30, 60, 120, 240, 480, 960, 1920, 3600, 3600 };
        foreach (var secs in expected)
        {
            BurnNetworkCode(p);
            var (code, wait) = p.RequestCode();
            Assert.Null(code);
            Assert.Equal(TimeSpan.FromSeconds(secs), wait);
            _now += wait - TimeSpan.FromSeconds(1);
            Assert.Null(p.RequestCode().Code); // still refused just before the wait is over
            _now += TimeSpan.FromSeconds(1);
        }
    }

    [Fact]
    public void ReplacingAGuessedAtNetworkCodeCountsToo()
    {
        var p = New();
        var (code, _) = p.RequestCode();
        Assert.Null(p.Pair(Wrong(code!), "x", null));
        _now += Pairing.NetworkSpacing;
        Assert.Equal(Pairing.NetworkSpacing, p.RequestCode().Wait); // asking again ends the guessed-at code: first strike
        Assert.Null(p.CurrentCode);
        _now += Pairing.NetworkSpacing;
        var second = p.RequestCode().Code;
        Assert.NotNull(second);
        Assert.Null(p.Pair(Wrong(second!), "x", null));
        _now += Pairing.NetworkSpacing;
        p.NewCode(); // replaced on the cabinet: the second guessed-at code is a strike
        Assert.Equal(TimeSpan.FromSeconds(60), p.RequestCode().Wait);
    }

    [Fact]
    public void FourGuessesPerCodeStillMeetTheEscalatingWait()
    {
        // One short of the limit each time, then a new code as soon as one is given: the attack must slow down.
        var p = New();
        var start = _now;
        int codes = 0, guesses = 0;
        while (_now - start < TimeSpan.FromMinutes(20))
        {
            var (code, wait) = p.RequestCode();
            if (code == null) { _now += wait; continue; }
            codes++;
            for (int i = 0; i < Pairing.MaxWrongTries - 1; i++, guesses++) Assert.Null(p.Pair(Wrong(code), "x", null));
            _now += TimeSpan.FromSeconds(1);
        }
        // Waits of 30 s, 1, 2, 4 and 8 min fit in 20 minutes; the 16-minute one does not.
        Assert.Equal(6, codes);
        Assert.Equal(24, guesses);
        // It goes on doubling up to the cap: the 7th code costs 32 minutes, the 8th an hour.
        Assert.Equal(TimeSpan.FromSeconds(1920), WaitAfterOneMoreGuessedCode(p));
        Assert.Equal(Pairing.MaxLockout, WaitAfterOneMoreGuessedCode(p));
    }

    TimeSpan WaitAfterOneMoreGuessedCode(Pairing p)
    {
        var (c, w) = p.RequestCode();
        if (c == null) { _now += w; c = p.RequestCode().Code; }
        for (int i = 0; i < Pairing.MaxWrongTries - 1; i++) Assert.Null(p.Pair(Wrong(c!), "x", null));
        _now += TimeSpan.FromSeconds(1);
        return p.RequestCode().Wait;
    }

    [Fact]
    public void CabinetCodePairsDuringALockoutAndSuccessResets()
    {
        var p = New();
        for (int i = 0; i < 4; i++) { BurnNetworkCode(p); _now += TimeSpan.FromHours(1); }
        BurnNetworkCode(p);
        Assert.Null(p.RequestCode().Code);

        var cabinet = p.NewCode(); // the cabinet menu is never refused and keeps the 5-tries limit
        for (int i = 0; i < Pairing.MaxWrongTries - 1; i++) Assert.Null(p.Pair(Wrong(cabinet), "x", null));
        Assert.Null(p.RequestCode().Code); // wrong tries on a cabinet code reset nothing
        Assert.NotNull(p.Pair(cabinet, "Phone", null));

        _now += Pairing.NetworkSpacing;
        BurnNetworkCode(p);
        Assert.Equal(Pairing.NetworkSpacing, p.RequestCode().Wait); // back to the first step
    }

    [Fact]
    public void CabinetCodeEndsAfterFiveWrongTriesWithoutAStrike()
    {
        var p = New();
        var code = p.NewCode();
        for (int i = 0; i < Pairing.MaxWrongTries; i++) Assert.Null(p.Pair(Wrong(code), "x", null));
        Assert.Null(p.CurrentCode);
        Assert.NotNull(p.RequestCode().Code);
    }

    [Theory]
    [InlineData("192.168.1.20", true)]
    [InlineData("127.0.0.1", true)]
    [InlineData("[::1]", true)]
    [InlineData("[fe80::1]", true)]
    [InlineData("localhost", true)]
    [InlineData("LOCALHOST", true)]
    [InlineData("cabinet", true)]
    [InlineData("Cabinet.local", true)]
    [InlineData("cabinet.local.", true)]
    [InlineData("evil.example.com", false)]
    [InlineData("cabinet.example.com", false)]
    [InlineData("localhost.example.com", false)]
    [InlineData("1.2.3.4.example.com", false)]
    [InlineData("2130706433", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void HostCheckAcceptsOnlyThisPc(string? host, bool ok) => Assert.Equal(ok, HostCheck.Allowed(host, "CABINET"));

    [Fact]
    public void ADeviceNotSeenFor90DaysIsRefusedAndRemoved()
    {
        var p = New();
        var old = p.Pair(p.NewCode(), "Old phone", null)!.Value;
        _now += TimeSpan.FromDays(60);
        var recent = p.Pair(p.NewCode(), "Tablet", null)!.Value;
        _now += TimeSpan.FromDays(31); // the old one: 91 days unseen; the recent one: 31
        Assert.Null(p.Check(old.Token, null));
        Assert.NotNull(p.Check(recent.Token, null));
        var stored = New();
        Assert.Equal(new[] { "Tablet" }, stored.Devices().Select(d => d.Name));
        Assert.DoesNotContain(old.Device.Id, File.ReadAllText(Store));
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
