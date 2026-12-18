using Multiball.Platform;

namespace Multiball.Tests;

public class HeartbeatTests
{
    [Fact]
    public void AgeIsSmallRightAfterABeat()
    {
        var name = @"Local\Multiball.heartbeat-test-" + Guid.NewGuid().ToString("N");
        using var app = Instance.Heartbeat.Create(name);
        using var watch = Instance.Heartbeat.Open(name)!;
        Assert.Null(watch.Age()); // never beat
        app.Beat();
        var age = watch.Age();
        Assert.NotNull(age);
        Assert.InRange(age!.Value, TimeSpan.Zero, TimeSpan.FromSeconds(2));
        Assert.Null(Instance.Heartbeat.Open(name + "-none"));
    }
}

public class BlankPasswordCacheTests
{
    [Fact]
    public void TheAnswerIsKeptForThisBootOnly()
    {
        var file = Path.Combine(Path.GetTempPath(), "mb-blank-" + Guid.NewGuid().ToString("N") + ".txt");
        try
        {
            var boot = SystemInfo.BootTimeUtc();
            File.WriteAllText(file, $"{boot:O}|abc\nset\n");
            Assert.False(SystemInfo.ReadCachedAnswer(file, $"{boot:O}|abc", boot));
            Assert.False(SystemInfo.ReadCachedAnswer(file, $"{boot:O}|abc", boot.AddMinutes(1))); // rounding
            Assert.Null(SystemInfo.ReadCachedAnswer(file, $"{boot:O}|other", boot)); // another account
            Assert.Null(SystemInfo.ReadCachedAnswer(file, $"{boot:O}|abc", boot.AddHours(5))); // another boot
            Assert.Null(SystemInfo.ReadCachedAnswer(file + ".none", "x|abc", boot));
        }
        finally { File.Delete(file); }
    }
}
