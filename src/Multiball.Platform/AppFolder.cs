namespace Multiball.Platform;

/// <summary>
/// The installed program runs from one fixed folder, app\current, whatever its version: Windows (the firewall's
/// "allow this app" answer, pinned shortcuts) knows programs by their path, so a path that changed with each update
/// made Windows ask again after every update. Each version is unpacked to app\&lt;version&gt; (the source for a
/// rollback); switching versions copies its files into app\current. Files in use (the running app and supervisor) are
/// renamed aside, which Windows allows, and deleted at a later start. Older installs had app\current as a junction to
/// app\&lt;version&gt;: the first switch turns it into a folder.
/// </summary>
public static class AppFolder
{
    const string Marker = ".version";
    const string Aside = ".mbold-";

    public static string Current(string appDir) => Path.Combine(appDir, "current");

    /// <summary>
    /// Deletes a folder once a process has ended (uninstall: the program runs from the folder it removes). A hidden
    /// PowerShell waits for the process, then tries for up to 20 seconds (other files may close a moment later).
    /// </summary>
    public static void DeleteAfterExit(string dir, int pid)
    {
        var lit = dir.Replace("'", "''");
        var script = $"Wait-Process -Id {pid} -ErrorAction SilentlyContinue; " +
                     $"for ($i = 0; $i -lt 20; $i++) {{ Remove-Item -LiteralPath '{lit}' -Recurse -Force -ErrorAction SilentlyContinue; " +
                     $"if (-not (Test-Path -LiteralPath '{lit}')) {{ break }}; Start-Sleep -Seconds 1 }}";
        var psi = new System.Diagnostics.ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false, CreateNoWindow = true,
            WorkingDirectory = Path.GetTempPath(), // not the folder being deleted
        };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-WindowStyle", "Hidden", "-Command", script }) psi.ArgumentList.Add(a);
        System.Diagnostics.Process.Start(psi)?.Dispose();
    }

    /// <summary>True while app\current is still a junction (an install from before the fixed folder).</summary>
    public static bool IsLink(string appDir) => new DirectoryInfo(Current(appDir)) is { Exists: true, LinkTarget: not null };

    /// <summary>The version folder (app\&lt;version&gt;) whose files app\current holds; null if none.</summary>
    public static string? Active(string appDir)
    {
        var info = new DirectoryInfo(Current(appDir));
        if (!info.Exists) return null;
        if (info.LinkTarget is { } t) return Path.GetFullPath(Path.Combine(appDir, t));
        var marker = Path.Combine(info.FullName, Marker);
        try { return File.Exists(marker) && File.ReadAllText(marker).Trim() is { Length: > 0 } v ? Path.Combine(Path.GetFullPath(appDir), v) : null; }
        catch (IOException) { return null; }
    }

    /// <summary>
    /// Makes app\current hold exactly the files of versionDir. Unchanged files stay; files in use are renamed aside;
    /// files the version does not have go, and so do folders that leaves empty. The version marker is written last:
    /// a switch cut short has none.
    /// </summary>
    public static void Activate(string appDir, string versionDir)
    {
        var src = Path.GetFullPath(versionDir).TrimEnd('\\');
        if (!File.Exists(Path.Combine(src, "multiball.exe"))) throw new IOException($"{src} holds no multiball.exe");
        var cur = Path.GetFullPath(Current(appDir));
        if (new DirectoryInfo(cur) is { Exists: true, LinkTarget: not null }) Directory.Delete(cur); // the junction only, never its target
        Directory.CreateDirectory(cur);
        var marker = Path.Combine(cur, Marker);
        if (File.Exists(marker)) File.Delete(marker);

        var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(src, f);
            wanted.Add(rel);
            var dest = Path.Combine(cur, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            if (File.Exists(dest))
            {
                if (Same(f, dest)) continue;
                Remove(dest);
            }
            File.Copy(f, dest);
        }
        foreach (var f in Directory.GetFiles(cur, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(cur, f);
            if (wanted.Contains(rel) || rel.Equals(Marker, StringComparison.OrdinalIgnoreCase) || rel.Contains(Aside)) continue;
            try { Remove(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        RemoveEmptyFolders(cur);
        File.WriteAllText(marker, Path.GetFileName(src));
    }

    /// <summary>
    /// True when app\current is a folder without a version marker: a switch was cut short (a power cut, a crash) and it
    /// may hold files of two versions.
    /// </summary>
    public static bool NeedsRepair(string appDir) =>
        new DirectoryInfo(Current(appDir)) is { Exists: true, LinkTarget: null } && !File.Exists(Path.Combine(Current(appDir), Marker));

    /// <summary>
    /// The version folder to repair a cut-short app\current from: <paramref name="preferred"/> (the version that ran
    /// before the switch) when it holds multiball.exe, else the newest app\&lt;version&gt; that does. Null if none.
    /// </summary>
    public static string? RepairSource(string appDir, string? preferred)
    {
        if (preferred != null && File.Exists(Path.Combine(preferred, "multiball.exe"))) return Path.GetFullPath(preferred);
        if (!Directory.Exists(appDir)) return null;
        return Directory.GetDirectories(appDir)
            .Select(d => (Dir: d, Ok: Version.TryParse(Path.GetFileName(d), out var v), V: v))
            .Where(x => x.Ok && File.Exists(Path.Combine(x.Dir, "multiball.exe")))
            .OrderByDescending(x => x.V)
            .Select(x => Path.GetFullPath(x.Dir))
            .FirstOrDefault();
    }

    /// <summary>
    /// An older install's app\current junction becomes a folder holding the same version: copied beside it first, then
    /// swapped in with one rename, so app\current is never half there. The running app and supervisor are unaffected
    /// (they run from app\&lt;version&gt;); their next start is from the fixed folder.
    /// </summary>
    public static void ConvertLink(string appDir)
    {
        if (!IsLink(appDir)) return;
        var active = Active(appDir);
        if (active == null || !File.Exists(Path.Combine(active, "multiball.exe"))) throw new IOException("app\\current points at no version");
        var cur = Path.GetFullPath(Current(appDir));
        var temp = cur + ".new";
        if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
        foreach (var f in Directory.GetFiles(active, "*", SearchOption.AllDirectories))
        {
            var dest = Path.Combine(temp, Path.GetRelativePath(active, f));
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.Copy(f, dest);
        }
        File.WriteAllText(Path.Combine(temp, Marker), Path.GetFileName(active.TrimEnd('\\')));
        Directory.Delete(cur); // the junction only
        try { Directory.Move(temp, cur); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Junction.Set(cur, active); throw; }
    }

    /// <summary>
    /// Deletes files earlier switches set aside; those still in use stay for another time. Returns how many went.
    /// Folders left empty go too: the ones a set-aside file kept, and the ones a switch made by an older version
    /// (which removed files only) left behind.
    /// </summary>
    public static int CleanUp(string appDir)
    {
        var cur = Current(appDir);
        if (!Directory.Exists(cur) || IsLink(appDir)) return 0;
        int n = 0;
        foreach (var f in Directory.GetFiles(cur, $"*{Aside}*", SearchOption.AllDirectories))
            try { File.Delete(f); n++; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        RemoveEmptyFolders(cur);
        return n;
    }

    // Folders under app\current that hold nothing (a version without some of the last one's folders), deepest first.
    // A version's own folders all hold files, so none of them goes. One that cannot go (in use) stays for another time.
    // Links (junctions) are neither followed nor removed: what they point at is not this folder's.
    static void RemoveEmptyFolders(string cur)
    {
        try
        {
            var all = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
            foreach (var d in Directory.GetDirectories(cur, "*", all).OrderByDescending(d => d.Length))
                try { if (!Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    // Copies keep the write time, so a file with the same size and time is the same file.
    static bool Same(string a, string b)
    {
        var x = new FileInfo(a); var y = new FileInfo(b);
        return x.Length == y.Length && x.LastWriteTimeUtc == y.LastWriteTimeUtc;
    }

    // Deleted if it can be; a file in use (a running exe, a loaded library) is renamed aside instead.
    static void Remove(string path)
    {
        try { File.Delete(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        if (File.Exists(path)) File.Move(path, path + Aside + Guid.NewGuid().ToString("N")[..8]);
    }
}
