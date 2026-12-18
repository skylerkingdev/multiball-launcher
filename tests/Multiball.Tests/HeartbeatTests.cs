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
