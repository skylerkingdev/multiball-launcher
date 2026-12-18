using Multiball.Core;

namespace Multiball.Tests;

public class DataSnapshotTests : IDisposable
{
    readonly string _root = Path.Combine(Path.GetTempPath(), "mb-snap-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    [Fact]
    public void ARollbackGetsTheDataFilesFromBeforeTheSwitch()
    {
        var f = new DataFolder(_root);
        File.WriteAllText(Path.Combine(_root, "library.json"), "{\"schemaVersion\":3}");
        File.WriteAllText(Path.Combine(_root, "settings.json"), "{\"a\":1}");
        DataSnapshot.Take(f, "1.0.1");

        // The new version writes its newer form.
        File.WriteAllText(Path.Combine(_root, "library.json"), "{\"schemaVersion\":4}");
        File.WriteAllText(Path.Combine(_root, "settings.json"), "{\"a\":2}");

        Assert.Equal(0, DataSnapshot.Restore(f, "1.0.2")); // not the switch it was taken for
        Assert.Equal(2, DataSnapshot.Restore(f, "1.0.1"));
        Assert.Equal("{\"schemaVersion\":3}", File.ReadAllText(Path.Combine(_root, "library.json")));
        Assert.Equal("{\"a\":1}", File.ReadAllText(Path.Combine(_root, "settings.json")));

        DataSnapshot.Take(f, "1.0.3"); // one snapshot is kept
        Assert.Equal(0, DataSnapshot.Restore(f, "1.0.1"));
        Assert.Single(Directory.GetDirectories(UpdateState.Folder(f)));
    }
}
