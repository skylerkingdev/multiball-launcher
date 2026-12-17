using System.Text;

namespace Multiball.Core;

public sealed class PlaceholderException(string message) : Exception(message);

public static class Placeholders
{
    /// <summary>
    /// Replaces {Key} with values (case-insensitive). "{{" and "}}" are literal braces. An unknown key throws, so a
    /// recipe typo is reported at launch instead of passing "{Tabel}" to a game.
    /// </summary>
    public static string Apply(string template, IReadOnlyDictionary<string, string> values)
    {
        var sb = new StringBuilder(template.Length);
        for (int i = 0; i < template.Length; i++)
        {
            char c = template[i];
            if (c == '{' && i + 1 < template.Length && template[i + 1] == '{') { sb.Append('{'); i++; continue; }
            if (c == '}' && i + 1 < template.Length && template[i + 1] == '}') { sb.Append('}'); i++; continue; }
            if (c != '{') { sb.Append(c); continue; }
            int end = template.IndexOf('}', i + 1);
            if (end < 0) throw new PlaceholderException($"Unclosed '{{' in \"{template}\"");
            var key = template[(i + 1)..end];
            if (!values.TryGetValue(key, out var v))
                throw new PlaceholderException($"Unknown placeholder {{{key}}} in \"{template}\"");
            sb.Append(v);
            i = end;
        }
        return sb.ToString();
    }

    /// <summary>Collapses the double spaces an empty placeholder leaves behind in an argument list.</summary>
    public static string TidyArguments(string args)
    {
        var parts = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', parts);
    }
}
