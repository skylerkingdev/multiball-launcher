using System.Net;

namespace Multiball.Web;

/// <summary>
/// The names the companion answers to: an IP address, "localhost", this PC's name, or its name with ".local". Any
/// other Host header is refused, so a web page on another site that points its own name at this PC (DNS rebinding)
/// cannot reach the API.
/// </summary>
public static class HostCheck
{
    /// <param name="host">The Host header's name part, without the port (IPv6 may keep its brackets).</param>
    public static bool Allowed(string? host, string machineName)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        var h = host.Trim();
        if (h.EndsWith('.')) h = h[..^1];
        if (h.StartsWith('[') && h.EndsWith(']')) h = h[1..^1];
        if (h.Length == 0) return false;
        if (IPAddress.TryParse(h, out var ip) && (h.Contains(':') || IsDottedQuad(h))) return true;
        if (h.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        if (string.IsNullOrEmpty(machineName)) return false;
        return h.Equals(machineName, StringComparison.OrdinalIgnoreCase)
            || h.Equals(machineName + ".local", StringComparison.OrdinalIgnoreCase);
    }

    // IPAddress.TryParse takes "1", "1.2" and "0x7f.1" as addresses; only the plain four-part form is an IP literal here.
    static bool IsDottedQuad(string h)
    {
        var parts = h.Split('.');
        return parts.Length == 4 && parts.All(p => p.Length is > 0 and <= 3 && p.All(char.IsAsciiDigit) && int.Parse(p) <= 255);
    }
}
