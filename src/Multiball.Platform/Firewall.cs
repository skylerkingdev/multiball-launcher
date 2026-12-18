using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Multiball.Platform;

/// <summary>
/// Windows Firewall and the companion: is Multiball Launcher allowed to take connections from phones, and letting it
/// (one elevated netsh run, so Windows asks for permission). The rules are read from the registry, which needs no
/// admin rights and reads the same on every Windows language.
/// </summary>
[SupportedOSPlatform("windows")]
public static class Firewall
{
    public enum State { Allowed, NoRule, Blocked, Off, Unknown }

    const string Policy = @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy";

    /// <summary>What the firewall does with inbound connections to the program.</summary>
    public static State Check(string exe)
    {
        try
        {
            using var policy = Registry.LocalMachine.OpenSubKey(Policy);
            if (policy == null) return State.Unknown;
            bool On(string profile) => (policy.OpenSubKey(profile)?.GetValue("EnableFirewall") as int? ?? 1) != 0;
            if (!On("StandardProfile") && !On("PublicProfile") && !On("DomainProfile")) return State.Off;
            using var rules = policy.OpenSubKey("FirewallRules");
            if (rules == null) return State.Unknown;
            return Evaluate(rules.GetValueNames().Select(n => rules.GetValue(n) as string ?? ""), exe);
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return State.Unknown; }
    }

    /// <summary>
    /// From the rule strings ("v2.30|Action=Allow|Active=TRUE|Dir=In|Profile=Private|App=C:\...|Name=...|"): a
    /// block rule for the program wins; an allow rule must cover the private and public networks (or all).
    /// </summary>
    public static State Evaluate(IEnumerable<string> rules, string exe)
    {
        var target = Path.GetFullPath(exe);
        bool blocked = false;
        var profiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in rules)
        {
            var f = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var ruleProfiles = new List<string>(); // Profile can appear more than once ("Profile=Private|Profile=Public")
            foreach (var part in rule.Split('|'))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                if (part[..eq].Equals("Profile", StringComparison.OrdinalIgnoreCase)) ruleProfiles.Add(part[(eq + 1)..]);
                else f[part[..eq]] = part[(eq + 1)..];
            }
            if (!f.TryGetValue("App", out var app) || !f.GetValueOrDefault("Dir", "").Equals("In", StringComparison.OrdinalIgnoreCase)) continue;
            if (f.GetValueOrDefault("Active", "TRUE").Equals("FALSE", StringComparison.OrdinalIgnoreCase)) continue;
            string path;
            try { path = Path.GetFullPath(Environment.ExpandEnvironmentVariables(app)); } catch (Exception e) when (e is ArgumentException or NotSupportedException) { continue; }
            if (!path.Equals(target, StringComparison.OrdinalIgnoreCase)) continue;
            if (f.TryGetValue("Protocol", out var proto) && proto is not ("6" or "256")) continue; // TCP or any
            if (f.GetValueOrDefault("Action", "").Equals("Block", StringComparison.OrdinalIgnoreCase)) { blocked = true; continue; }
            if (ruleProfiles.Count == 0) { profiles.Add("Private"); profiles.Add("Public"); } // no profile: all of them
            else foreach (var p in ruleProfiles) profiles.Add(p);
        }
        if (blocked) return State.Blocked;
        return profiles.Contains("Private") && profiles.Contains("Public") ? State.Allowed : State.NoRule;
    }

    /// <summary>
    /// Lets the program take connections on every network type, from the local subnet only: removes its inbound rules
    /// (a block rule left by a dismissed prompt would win over any allow rule) and adds one allow rule. Windows asks
    /// for permission (UAC). Returns null when done, or why not. An older rule without the subnet limit is left as it
    /// is until this runs again.
    /// </summary>
    public static string? Allow(string exe, string ruleName = "Multiball Launcher")
    {
        var q = '"';
        var netsh = Path.Combine(Environment.SystemDirectory, "netsh.exe");
        var args = $"/s /c {q}{q}{netsh}{q} advfirewall firewall delete rule name=all dir=in program={q}{exe}{q} >nul & " +
                   $"{q}{netsh}{q} advfirewall firewall add rule name={q}{ruleName}{q} dir=in action=allow program={q}{exe}{q} protocol=tcp profile=any remoteip=localsubnet enable=yes{q}";
        return RunElevated(args);
    }

    /// <summary>Removes the rule with this name (one UAC prompt). Null when done, or why not.</summary>
    public static string? Remove(string ruleName = "Multiball Launcher")
    {
        var q = '"';
        var netsh = Path.Combine(Environment.SystemDirectory, "netsh.exe");
        return RunElevated($"/s /c {q}{q}{netsh}{q} advfirewall firewall delete rule name={q}{ruleName}{q} dir=in{q}");
    }

    /// <summary>Whether an inbound rule with this name is in the firewall (read from the registry, no admin).</summary>
    public static bool HasRule(string ruleName = "Multiball Launcher")
    {
        try
        {
            using var rules = Registry.LocalMachine.OpenSubKey(Policy + @"\FirewallRules");
            if (rules == null) return false;
            return rules.GetValueNames().Any(n => (rules.GetValue(n) as string ?? "").Split('|')
                .Any(p => p.Equals("Name=" + ruleName, StringComparison.OrdinalIgnoreCase)));
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { return false; }
    }

    static string? RunElevated(string args)
    {
        var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        try
        {
            using var p = Process.Start(new ProcessStartInfo(cmd, args) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden });
            if (p == null) return "Windows did not start the firewall change.";
            if (!p.WaitForExit(30000)) return "The firewall change did not finish.";
            return p.ExitCode == 0 ? null : $"The firewall change failed (code {p.ExitCode}).";
        }
        catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1223) { return "Windows' permission prompt was cancelled."; }
        catch (System.ComponentModel.Win32Exception e) { return $"Could not ask Windows: {e.Message}"; }
    }
}
