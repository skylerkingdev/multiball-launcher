using System.Diagnostics;
using System.Runtime.InteropServices;
using Multiball.Core;
using Multiball.Platform;

namespace Multiball.Launch;

/// <summary>
/// Runs a game's helper programs (feedback, lighting or other tools set on its list or on the game): starts them before
/// the game and closes the ones it started once the game ends. A helper that was already running is left alone, both
/// ways. Programs a helper started itself (a backglass, say) are ended with it if they outlive it. Closing runs on a
/// worker thread so the wheel comes back at once.
/// </summary>
public sealed class HelperRunner
{
    readonly IPlatform _platform;
    readonly List<(HelperSpec Spec, Process Process)> _started = new();

    public HelperRunner(IPlatform platform) => _platform = platform;

    /// <summary>The closing that <see cref="CloseAll"/> started last, and any still going on before it.</summary>
    Task _closing = Task.CompletedTask;
    const int WaitForClosingMs = 10_000;

    public void StartAll(IReadOnlyCollection<HelperSpec> helpers)
    {
        if (helpers.Count == 0) return;
        // A game started right after another: a helper still closing from the last one would pass for one that is
        // running already, be left as it is, and then be gone during this game.
        if (!_closing.Wait(WaitForClosingMs)) Log.Warn("helpers of the last game are still closing; not waiting longer");
        foreach (var h in helpers)
        {
            var exe = Path.GetFileNameWithoutExtension(h.Target);
            if (IsExecutable(h.Target) && Process.GetProcessesByName(exe).Length > 0)
            {
                Log.Info($"helper {h.Name}: already running, left as it is");
                continue;
            }
            try
            {
                var p = Process.Start(new ProcessStartInfo(h.Target, h.Arguments)
                {
                    UseShellExecute = true,
                    WorkingDirectory = Directory.Exists(h.WorkingDirectory) ? h.WorkingDirectory : "",
                    WindowStyle = ProcessWindowStyle.Minimized,
                });
                Log.Info($"helper {h.Name}: started {h.Target} {h.Arguments}".TrimEnd());
                if (p != null && !h.KeepRunning) _started.Add((h, p));
                else p?.Dispose();
            }
            catch (Exception e) { Log.Warn($"helper {h.Name}: could not start {h.Target}: {e.Message}"); }
        }
    }

    /// <summary>Closes the helpers this runner started (in the background): their close command or a close request, then force.</summary>
    public void CloseAll()
    {
        if (_started.Count == 0) return;
        var list = _started.ToList();
        _started.Clear();
        _closing = Task.WhenAll(_closing, Task.Run(() =>
        {
            foreach (var (h, p) in list)
            {
                try
                {
                    if (p.HasExited) { Log.Info($"helper {h.Name}: had already ended"); continue; }
                    var children = Descendants(p.Id, p.StartTime);
                    Process? closer = null;
                    if (h.CloseTarget != null)
                    {
                        closer = Process.Start(new ProcessStartInfo(h.CloseTarget, h.CloseArguments) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden });
                        Log.Info($"helper {h.Name}: asked to close with {h.CloseTarget} {h.CloseArguments}".TrimEnd());
                    }
                    else Log.Info($"helper {h.Name}: asked to close ({_platform.RequestClose(p.Id)} windows)");
                    if (!p.WaitForExit(h.CloseTimeout * 1000))
                    {
                        p.Kill(entireProcessTree: true);
                        Log.Warn($"helper {h.Name}: did not close within {h.CloseTimeout} s, ended");
                    }
                    else Log.Info($"helper {h.Name}: closed");
                    EndLeftovers(h, children);
                    // Often the helper's own program with a close argument: it must be gone too, or StartAll takes it for the helper.
                    using (closer) closer?.WaitForExit(2000);
                }
                catch (Exception e) { Log.Warn($"helper {h.Name}: closing failed: {e.Message}"); }
                finally { p.Dispose(); }
            }
        }));
    }

    /// <summary>Ends what the helper started that is still running a moment after it closed.</summary>
    static void EndLeftovers(HelperSpec h, List<Process> children)
    {
        if (children.Count == 0) return;
        var deadline = DateTime.Now.AddSeconds(2);
        foreach (var c in children)
        {
            try
            {
                int wait = Math.Max(0, (int)(deadline - DateTime.Now).TotalMilliseconds);
                if (!c.WaitForExit(wait))
                {
                    var name = c.ProcessName;
                    c.Kill(entireProcessTree: true);
                    Log.Info($"helper {h.Name}: ended {name}, which it had started");
                }
            }
            catch (Exception e) { Log.Warn($"helper {h.Name}: could not end a program it started: {e.Message}"); }
            finally { c.Dispose(); }
        }
    }

    /// <summary>All running processes below pid, started after the parent (a reused pid is not a child).</summary>
    static List<Process> Descendants(int pid, DateTime parentStart)
    {
        var parents = new Dictionary<int, List<int>>();
        var snap = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return new();
        try
        {
            var e = new PROCESSENTRY32 { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32>() };
            for (bool ok = Process32FirstW(snap, ref e); ok; ok = Process32NextW(snap, ref e))
            {
                if (!parents.TryGetValue((int)e.th32ParentProcessID, out var kids)) parents[(int)e.th32ParentProcessID] = kids = new();
                kids.Add((int)e.th32ProcessID);
            }
        }
        finally { CloseHandle(snap); }
        var found = new List<Process>();
        var queue = new Queue<(int Pid, DateTime Start)>([(pid, parentStart)]);
        while (queue.Count > 0)
        {
            var (parent, start) = queue.Dequeue();
            foreach (var child in parents.GetValueOrDefault(parent) ?? new())
            {
                try
                {
                    var c = Process.GetProcessById(child);
                    if (c.StartTime < start) { c.Dispose(); continue; }
                    found.Add(c);
                    queue.Enqueue((child, c.StartTime));
                }
                catch { /* gone, or not ours to see */ }
            }
        }
        return found;
    }

    const uint TH32CS_SNAPPROCESS = 2;
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct PROCESSENTRY32
    {
        public uint dwSize, cntUsage, th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID, cntThreads, th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
    }
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr snap, ref PROCESSENTRY32 e);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr snap, ref PROCESSENTRY32 e);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    static bool IsExecutable(string target) =>
        Path.GetExtension(target).Equals(".exe", StringComparison.OrdinalIgnoreCase) && !target.Contains("://");
}
