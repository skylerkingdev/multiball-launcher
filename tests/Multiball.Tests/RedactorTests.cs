using Multiball.Core;

namespace Multiball.Tests;

public class RedactorTests
{
    static readonly Redactor R = new(@"C:\Users\Ann", new[] { "Ann's Pixel", "Device", "Kitchen iPad" }, "PINCAB");

    [Fact]
    public void ALogLineComesOutRedacted()
    {
        var line = @"2026-12-18 20:01:02.123 INFO paired Ann's Pixel (a1b2c3) from 192.168.1.23; table C:\Users\Ann\Documents\Tables\MM.vpx on PINCAB";
        var r = R.Redact(line);
        Assert.Equal(@"2026-12-18 20:01:02.123 INFO paired <device> (a1b2c3) from <ip>; table %USERPROFILE%\Documents\Tables\MM.vpx on <pc>", r);
    }

    [Fact]
    public void JsonPathsAndIpv6AreRedactedButVersionsStay()
    {
        Assert.Equal(@"""folder"": ""%USERPROFILE%\\Tables""", R.Redact(@"""folder"": ""C:\\Users\\Ann\\Tables"""));
        Assert.Equal("from <ip> and <ip>", R.Redact("from fe80::1c2d:3e4f%12 and 2001:db8:0:0:0:0:0:1"));
        Assert.Equal("Multiball 0.9.50.0, loopback 127.0.0.1, GPU driver 32.0.15.6094", R.Redact("Multiball 0.9.50.0, loopback 127.0.0.1, GPU driver 32.0.15.6094"));
        Assert.Equal("supervisor 1.0.0.0 starting, VPinMAME 3.6.0.1, DNS 8.8.8.8", R.Redact("supervisor 1.0.0.0 starting, VPinMAME 3.6.0.1, DNS 8.8.8.8"));
        Assert.Equal("<ip>, <ip>, <ip> and <ip>; not 172.32.0.1", R.Redact("10.0.0.7, 172.16.4.2, 169.254.10.20 and 192.168.0.1; not 172.32.0.1"));
        Assert.Equal(@"C:\Users\Anna\x and Kitchen iPads", R.Redact(@"C:\Users\Anna\x and Kitchen iPads")); // other folders, other words
        Assert.Equal("Device ab12 removed", R.Redact("Device ab12 removed")); // the default name stays
    }
}
