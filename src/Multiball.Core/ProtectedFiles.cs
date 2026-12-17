using System.Security.Cryptography;
using System.Text;

namespace Multiball.Core;

/// <summary>
/// Keeps settings files the way the user wants them (R-REC-4). The first time a protected file is seen, its current
/// content becomes the known-good copy. Before each launch a changed file is saved to history and the known-good copy
/// is put back (read-only files stay read-only). AcceptCurrent makes today's content the new known-good copy.
/// </summary>
public sealed class ProtectedFiles(string root)
{
    string Dir(string path) => Path.Combine(root, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToLowerInvariant())))[..16]);

    /// <summary>Returns a line per file that was restored or newly recorded.</summary>
    public List<string> Check(IEnumerable<string> files)
    {
        var report = new List<string>();
        foreach (var path in files)
        {
            try
            {
                if (!File.Exists(path)) { report.Add($"protected file missing: {path}"); continue; }
                var dir = Dir(path);
                var good = Path.Combine(dir, "known-good");
                if (!File.Exists(good))
                {
                    Directory.CreateDirectory(dir);
                    File.WriteAllText(Path.Combine(dir, "path.txt"), path);
                    File.Copy(path, good);
                    report.Add($"recorded known-good copy of {path}");
                    continue;
                }
                if (SameContent(path, good)) continue;
                var history = Path.Combine(dir, "history");
                Directory.CreateDirectory(history);
                File.Copy(path, Path.Combine(history, DateTime.Now.ToString("yyyyMMdd-HHmmss")), overwrite: true);
                var attrs = File.GetAttributes(path);
                bool readOnly = attrs.HasFlag(FileAttributes.ReadOnly);
                if (readOnly) File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
                var tmp = path + ".multiball-tmp";
                File.Copy(good, tmp, overwrite: true);
                File.Move(tmp, path, overwrite: true);
                if (readOnly) File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
                report.Add($"restored {path} (changed copy kept in history)");
            }
            catch (Exception e) { report.Add($"could not check {path}: {e.Message}"); }
        }
        return report;
    }

    public void AcceptCurrent(string path)
    {
        var dir = Dir(path);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "path.txt"), path);
        File.Copy(path, Path.Combine(dir, "known-good"), overwrite: true);
    }

    static bool SameContent(string a, string b)
    {
        var fa = new FileInfo(a); var fb = new FileInfo(b);
        if (fa.Length != fb.Length) return false;
        return File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));
    }
}
