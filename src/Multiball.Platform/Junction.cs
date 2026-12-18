using System.Diagnostics;

namespace Multiball.Platform;

/// <summary>
/// Directory junctions (no admin rights needed). Installs before the fixed program folder had app\current as a junction
/// to app\&lt;version&gt;; AppFolder now keeps a real folder there and uses this only to put a junction back if
/// turning one into a folder fails.
/// </summary>
public static class Junction
{
    /// <summary>The folder a junction points to; the folder itself when it is not a junction; null if there is none.</summary>
    public static string? Resolve(string path)
    {
        var info = new DirectoryInfo(path);
        if (!info.Exists) return null;
        return info.LinkTarget is { } t ? Path.GetFullPath(t) : info.FullName;
    }

    public static void Set(string link, string target)
    {
        if (Directory.Exists(link)) Directory.Delete(link); // removes the junction, never the target's files
        var p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
        p.WaitForExit();
        if (p.ExitCode != 0 || !Directory.Exists(link)) throw new IOException($"could not link {link} to {target}");
    }
}
