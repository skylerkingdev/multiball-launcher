using System.Text.RegularExpressions;

namespace Multiball.Core;

/// <summary>
/// Takes personal details out of text going into a report: the user's profile folder becomes %USERPROFILE%, network
/// addresses become &lt;ip&gt;, and the names of paired devices and of the PC become &lt;device&gt; and &lt;pc&gt;.
/// What is left (versions, table names, settings, errors) is what helps find a problem.
/// </summary>
public sealed class Redactor
{
    readonly List<Regex> _paths = new();
    readonly List<(Regex Name, string To)> _names = new();

    // IPv4: only the private and link-local ranges (10/8, 172.16/12, 192.168/16, 169.254/16), the addresses of a home
    // network. Anything else of four numbers is far more often a version (VPinMAME 3.6.0.1) than an address.
    const string Octet = @"(?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)";
    static readonly Regex V4 = new($@"(?<![\w.])(?:10\.{Octet}|172\.(?:1[6-9]|2\d|3[01])|192\.168|169\.254)\.{Octet}\.{Octet}(?![\w.])", RegexOptions.Compiled);
    // IPv6: eight groups, or a shortened form with "::" (times such as 20:01:02 have neither).
    static readonly Regex V6 = new(@"(?<![\w:])(?:[0-9A-Fa-f]{1,4}(?::[0-9A-Fa-f]{1,4}){7}|(?:[0-9A-Fa-f]{1,4}(?::[0-9A-Fa-f]{1,4})*)?::(?:[0-9A-Fa-f]{1,4}(?::[0-9A-Fa-f]{1,4})*)?)(?:%\w+)?(?![\w:])", RegexOptions.Compiled);

    /// <param name="profile">The user's profile folder (C:\Users\name).</param>
    /// <param name="deviceNames">Names of paired devices.</param>
    /// <param name="machineName">This PC's name.</param>
    public Redactor(string? profile, IEnumerable<string> deviceNames, string? machineName = null)
    {
        if (!string.IsNullOrWhiteSpace(profile))
        {
            var p = profile.TrimEnd('\\', '/');
            // As written in logs, in JSON (backslashes doubled) and with forward slashes; not C:\Users\ann inside
            // C:\Users\anna.
            foreach (var form in new[] { p.Replace("\\", "\\\\"), p, p.Replace('\\', '/') }.Distinct())
                _paths.Add(new Regex($@"{Regex.Escape(form)}(?![\w.-])", RegexOptions.IgnoreCase));
        }
        // Longer names first, so "Living room tablet" goes before "tablet". Very short or generic names would take
        // ordinary words with them, and stay.
        foreach (var n in deviceNames.Select(n => n.Trim()).Where(n => n.Length >= 3 && !n.Equals("Device", StringComparison.OrdinalIgnoreCase))
                     .Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(n => n.Length))
            _names.Add((Whole(n), "<device>"));
        if (machineName is { Length: >= 3 }) _names.Add((Whole(machineName), "<pc>"));
    }

    static Regex Whole(string s) => new($@"(?<![\w]){Regex.Escape(s)}(?![\w])", RegexOptions.IgnoreCase);

    public string Redact(string text)
    {
        foreach (var path in _paths) text = path.Replace(text, "%USERPROFILE%");
        text = V4.Replace(text, "<ip>");
        text = V6.Replace(text, "<ip>");
        foreach (var (name, to) in _names) text = name.Replace(text, to);
        return text;
    }
}
