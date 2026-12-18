using Multiball.Core;

namespace Multiball.Tests;

public class LogRollTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "mb-logs-" + Guid.NewGuid().ToString("N"));
    public LogRollTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    string Make(string name, long size, DateTime? written = null)
    {
        var p = Path.Combine(_dir, name);
        using (var f = File.Create(p)) f.SetLength(size);
        if (written != null) File.SetLastWriteTimeUtc(p, written.Value);
        return p;
    }

    [Fact]
    public void AFullDayGoesOnInTheNextPart()
    {
        var day = new DateTime(2026, 12, 18);
        Assert.EndsWith("multiball-20261218.log", Log.PartFor(_dir, "multiball", day));
        Make("multiball-20261218.log", Log.MaxBytes);
        Assert.EndsWith("multiball-20261218.1.log", Log.PartFor(_dir, "multiball", day));
        Make("multiball-20261218.1.log", Log.MaxBytes);
        Make("multiball-20261218.2.log", 10);
        Assert.EndsWith("multiball-20261218.2.log", Log.PartFor(_dir, "multiball", day));
    }

    [Fact]
    public void TheTotalAndTheDaysAreBounded()
    {
        for (int d = 1; d <= 20; d++) Make($"multiball-202612{d:00}.log", 100);
        for (int n = 1; n <= 12; n++) Make($"multiball-20261220.{n}.log", Log.MaxBytes);
        Make("watch-20261101.log", 100); // another prefix is left alone

        Log.Prune(_dir, "multiball");

        var left = Directory.GetFiles(_dir).Select(Path.GetFileName).ToList();
        Assert.Contains("multiball-20261220.12.log", left); // the newest part
        Assert.DoesNotContain("multiball-20261220.1.log", left); // over 50 MB: the oldest parts went
        Assert.True(left.Where(n => n!.StartsWith("multiball-")).Sum(n => new FileInfo(Path.Combine(_dir, n!)).Length) <= Log.MaxTotalBytes);
        Assert.DoesNotContain("multiball-20261201.log", left); // past 14 days
        Assert.Contains("watch-20261101.log", left);
    }

    [Fact]
    public void TheReportTakesTheNewestFiles()
    {
        var t = new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);
        Make("multiball-20261218.log", 10, t.AddHours(-3));
        Make("multiball-20261218.1.log", 10, t.AddHours(-1));
        Make("watch-20261218.log", 10, t.AddHours(-2));
        Make("multiball-20261217.log", 10, t.AddDays(-1));
        Assert.Equal(new[] { "multiball-20261218.1.log", "watch-20261218.log", "multiball-20261218.log" },
            Log.Newest(_dir, 3).Select(Path.GetFileName));
    }
}
