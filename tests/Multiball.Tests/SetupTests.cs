using System.Security.Cryptography;
using Multiball.Core;
using Multiball.Web;

namespace Multiball.Tests;

public class SetupTests
{
    [Fact]
    public void Names_are_read_from_file_names()
    {
        Assert.Equal(("Medieval Madness", "Williams", 1997), Placement.ParseName("Medieval Madness (Williams 1997) VPW 1.2"));
        Assert.Equal(("Jack-Bot", "Williams", 1995), Placement.ParseName("Jack-Bot (Williams, 1995)"));
        var plain = Placement.ParseName("my_table_v2");
        Assert.Equal("my table v2", plain.Name);
        Assert.Null(plain.Year);
    }

    [Fact]
    public void Rules_match_and_fill_placeholders()
    {
        var list = new GameList { Placement = { new() { Pattern = "*.directb2s;*.vbs", Target = "{GameFolder}" }, new() { Pattern = "*.zip", Target = @"C:\PinMAME\roms" } } };
        Assert.Equal("{GameFolder}", Placement.Match(list, "Table.VBS")!.Target);
        Assert.Equal(@"C:\PinMAME\roms", Placement.Match(list, "mm_109c.zip")!.Target);
        Assert.Null(Placement.Match(list, "readme.rtf"));
        var values = new Dictionary<string, string> { ["GameFolder"] = @"C:\Tables\MM", ["Rom"] = "mm_109c" };
        Assert.Equal(@"C:\PinMAME\altcolor\mm_109c", Placement.ResolveTarget(@"C:\PinMAME\altcolor\{Rom}", values));
        Assert.Null(Placement.ResolveTarget(@"C:\PinMAME\altcolor\{Rom}", new Dictionary<string, string>()));
    }

    [Fact]
    public void A_game_owns_its_folder_only_when_alone_in_it()
    {
        using var t = new TempDir();
        var root = Path.Combine(t.Path, "Tables");
        Directory.CreateDirectory(Path.Combine(root, "A"));
        Directory.CreateDirectory(Path.Combine(root, "Shared"));
        var lib = new Library(new LibraryData(), new StatsData());
        lib.Data.Lists.Add(new GameList { Id = "vpx", Recipe = "vpx", Sources = { new FolderSource { Folder = root, Pattern = "*.vpx" } } });
        var a = new Game { Id = "a", List = "vpx", File = Path.Combine(root, "A", "a.vpx") };
        var b = new Game { Id = "b", List = "vpx", File = Path.Combine(root, "Shared", "b.vpx") };
        var c = new Game { Id = "c", List = "vpx", File = Path.Combine(root, "Shared", "c.vpx") };
        var top = new Game { Id = "d", List = "vpx", File = Path.Combine(root, "d.vpx") };
        lib.Data.Games.AddRange(new[] { a, b, c, top });
        Assert.Equal(Path.Combine(root, "A"), Placement.GameFolder(lib, a));
        Assert.Null(Placement.GameFolder(lib, b));
        Assert.Null(Placement.GameFolder(lib, top)); // the list's own folder is never a game's folder
    }

    [Fact]
    public void An_archive_cut_short_lists_what_it_holds_and_can_be_put_back()
    {
        using var t = new TempDir();
        var a = Path.Combine(t.Path, "Tables", "a.vpx");
        var b = Path.Combine(t.Path, "Tables", "b.ini");
        var c = Path.Combine(t.Path, "Tables", "c.vbs");
        Directory.CreateDirectory(Path.GetDirectoryName(a)!);
        File.WriteAllText(a, "a"); File.WriteAllText(b, "b"); File.WriteAllText(c, "c");
        var archive = new FileArchive(Path.Combine(t.Path, "archive"));
        using (new FileStream(b, FileMode.Open, FileAccess.Read, FileShare.None)) // in use: its move fails
            Assert.ThrowsAny<IOException>(() => archive.Stash(new[] { a, b, c }, "removed"));

        var entry = Assert.Single(archive.Entries());
        Assert.Equal(a, Assert.Single(entry.Files).Original);
        Assert.False(File.Exists(a));
        Assert.True(File.Exists(b) && File.Exists(c));

        archive.Restore(entry.Id);
        Assert.Equal("a", File.ReadAllText(a));
        Assert.Empty(archive.Entries());
    }

    [Fact]
    public void Archive_stashes_and_restores()
    {
        using var t = new TempDir();
        var game = Path.Combine(t.Path, "Tables", "A");
        Directory.CreateDirectory(game);
        File.WriteAllText(Path.Combine(game, "a.vpx"), "v1");
        File.WriteAllText(Path.Combine(game, "a.ini"), "ini");
        var archive = new FileArchive(Path.Combine(t.Path, "archive"));
        var e = archive.Stash(new[] { game }, "removed")!;
        Assert.Equal(2, e.Files.Count);
        Assert.False(Directory.Exists(game));
        File.WriteAllText(Path.Combine(t.Path, "other.txt"), "x");
        Assert.Null(archive.Stash(new[] { Path.Combine(t.Path, "nothing.txt") }, "none"));

        Directory.CreateDirectory(game);
        File.WriteAllText(Path.Combine(game, "a.vpx"), "v2");
        archive.Restore(e.Id);
        Assert.Equal("v1", File.ReadAllText(Path.Combine(game, "a.vpx")));
        // what was there is archived in turn, not lost
        var replaced = Assert.Single(archive.Entries());
        Assert.Equal("v2", File.ReadAllText(Path.Combine(archive.Root, replaced.Id, replaced.Files[0].Stored)));
        // put back in turn: the reason still says it once
        Assert.Equal("replaced when restoring removed", replaced.Reason);
        archive.Restore(replaced.Id);
        Assert.Equal("v2", File.ReadAllText(Path.Combine(game, "a.vpx")));
        replaced = Assert.Single(archive.Entries());
        Assert.Equal("replaced when restoring removed", replaced.Reason);
        archive.Delete(replaced.Id);
        Assert.Empty(archive.Entries());
    }

    [Fact]
    public void Putting_back_again_after_it_stopped_half_way_keeps_what_was_back_already()
    {
        using var t = new TempDir();
        var a = t.File(@"Tables\a.vpx");
        var b = t.File(@"Tables\b.ini");
        File.WriteAllText(a, "a"); File.WriteAllText(b, "b");
        var archive = new FileArchive(Path.Combine(t.Path, "archive"));
        var e = archive.Stash(new[] { a, b }, "removed")!;
        var held = Path.Combine(archive.Root, e.Id, e.Files.Single(f => f.Original == b).Stored);
        using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.Read)) // in use: it cannot be moved
            Assert.ThrowsAny<IOException>(() => archive.Restore(e.Id));
        Assert.True(File.Exists(a));
        Assert.False(File.Exists(b));

        archive.Restore(e.Id);
        Assert.Equal("a", File.ReadAllText(a));
        Assert.Equal("b", File.ReadAllText(b));
        Assert.Empty(archive.Entries());
    }

    [Fact]
    public void What_a_Mac_adds_to_a_zip_is_told_from_a_tables_files()
    {
        Assert.True(Placement.IsMacExtra("__MACOSX/Table/._Table.vpx"));
        Assert.True(Placement.IsMacExtra(@"Table\__macosx\._Table.directb2s"));
        Assert.False(Placement.IsMacExtra("Table/Table.vpx"));
        Assert.False(Placement.IsMacExtra("My __MACOSX table.vpx"));
    }

    [Fact]
    public void Read_only_files_do_not_stop_a_folder_of_ours_from_being_deleted()
    {
        using var t = new TempDir();
        // An archived table whose owner made its files read-only: put back, and deleted for good.
        var table = t.File(@"Tables\A\a.vpx");
        var ini = t.File(@"Tables\A\a.ini");
        File.SetAttributes(table, FileAttributes.ReadOnly | FileAttributes.Archive);
        File.SetAttributes(ini, FileAttributes.ReadOnly);
        var archive = new FileArchive(Path.Combine(t.Path, "archive"));
        var e = archive.Stash(new[] { Path.Combine(t.Path, "Tables", "A") }, "removed")!;
        archive.Restore(e.Id);
        Assert.True(File.Exists(table));
        Assert.False(Directory.Exists(Path.Combine(archive.Root, e.Id)));
        e = archive.Stash(new[] { table, ini }, "removed again")!;
        archive.Delete(e.Id);
        Assert.Empty(archive.Entries());
        Assert.False(Directory.Exists(Path.Combine(archive.Root, e.Id)));

        // A folder as versions up to 0.9.57 left it: read-only copies in read-only folders. A link in it to another
        // folder goes as a link: what it points at stays, read-only as it was.
        var kept = t.File(@"Elsewhere\keep.txt");
        File.SetAttributes(kept, FileAttributes.ReadOnly);
        var old = Path.Combine(t.Path, "protected");
        var copy = t.File(@"protected\1\known-good\Settings.ini");
        File.SetAttributes(copy, FileAttributes.ReadOnly | FileAttributes.Archive);
        new DirectoryInfo(Path.Combine(old, "1")).Attributes |= FileAttributes.ReadOnly;
        Multiball.Platform.Junction.Set(Path.Combine(old, "link"), Path.GetDirectoryName(kept)!);
        Assert.ThrowsAny<Exception>(() => Directory.Delete(old, recursive: true)); // as it failed before
        Folders.Delete(old);
        Assert.False(Directory.Exists(old));
        Assert.True(File.Exists(kept) && new FileInfo(kept).IsReadOnly);
        File.SetAttributes(kept, FileAttributes.Normal); // so the test's own folder can go
        Folders.Delete(Path.Combine(t.Path, "nothing there")); // not there: nothing to do
    }

    [Fact]
    public async Task Uploads_resume_and_check_their_hash()
    {
        using var t = new TempDir();
        var uploads = new Uploads(Path.Combine(t.Path, "uploads"));
        var data = RandomNumberGenerator.GetBytes(100_000);
        var u = uploads.Create("../evil/Table.vpx", data.Length, "test");
        Assert.Equal("Table.vpx", u.Name);

        await uploads.WriteChunk(u.Id, 0, new MemoryStream(data, 0, 60_000), Hex(data.AsSpan(0, 60_000)), default);
        // a gap is refused; the client asks where to resume
        await Assert.ThrowsAsync<InvalidOperationException>(() => uploads.WriteChunk(u.Id, 70_000, new MemoryStream(data, 70_000, 30_000), null, default));
        Assert.Equal(60_000, uploads.Get(u.Id)!.Received);
        // a damaged chunk is refused
        await Assert.ThrowsAsync<InvalidDataException>(() => uploads.WriteChunk(u.Id, 60_000, new MemoryStream(new byte[40_000]), Hex(data.AsSpan(60_000)), default));
        // sending a chunk again overwrites from its offset
        await uploads.WriteChunk(u.Id, 50_000, new MemoryStream(data, 50_000, 50_000), Hex(data.AsSpan(50_000)), default);
        var done = await uploads.Complete(u.Id, Hex(data));
        Assert.Equal("ready", done.State);
        Assert.Equal(data, File.ReadAllBytes(uploads.DataPath(u.Id)));

        var bad = uploads.Create("x.zip", 3, null);
        await uploads.WriteChunk(bad.Id, 0, new MemoryStream(new byte[] { 1, 2, 3 }), null, default);
        Assert.Equal("failed", (await uploads.Complete(bad.Id, Hex(new byte[] { 9 }))).State);
    }

    static string Hex(ReadOnlySpan<byte> b) => Convert.ToHexString(SHA256.HashData(b));
}
