using System.Text;
using System.Text.RegularExpressions;

namespace DesktopMemo;

// The existing database keeps the portable source. The editor, reading view,
// library and clipboard all interpret the same small set of formatting rules.
internal static class NoteMarkup
{
    internal const int Italic = 1, Bold = 2;
    internal const string Bullet = "- ", Task = "- [ ] ", Checked = "- [x] ", Quote = "> ",
        Heading = "# ", Subheading = "## ", Divider = "---", Code = "    ";
    private static readonly string[] Prefixes = [Task, Checked, "- [X] ", Bullet, Quote, Heading, Subheading,
        "### ", "#### ", "##### ", "###### ", Code];
    private static readonly Regex Stars = new(@"\*+", RegexOptions.Compiled);

    internal static (string Kind, string Content) Line(string source)
    {
        // Earlier versions could prepend a list marker to a separator.
        if (source.TrimEnd() is Divider or "- ---") return (Divider, "");
        if (source.StartsWith(Code) && NotePicture.Placeholder.IsMatch(source)) return ("",source);
        foreach (var prefix in Prefixes)
            if (source.StartsWith(prefix, StringComparison.Ordinal))
                return (prefix == "- [X] " ? Checked : prefix, source[prefix.Length..]);
        return ("", source);
    }

    internal static IEnumerable<(string Text, int Style)> Spans(string source)
    {
        if (!source.Contains('*'))
        {
            if (source.Length != 0) yield return (source, 0);
            yield break;
        }
        // A single star toggles italic, two toggle bold, three toggle both.
        // Only paired delimiters are consumed, so e.g. 2 * 3 and *.txt survive.
        var markers = new List<(int Start, int Length, int Mask)>();
        int italic = -1, bold = -1;
        foreach (Match match in Stars.Matches(source))
        {
            if (match.Length > 3) continue;
            int left = match.Index, right = left + match.Length;
            bool open = right < source.Length && !char.IsWhiteSpace(source[right]);
            bool close = left > 0 && !char.IsWhiteSpace(source[left-1]);
            if (!open && !close) continue;
            int index = markers.Count;
            markers.Add((left, match.Length, 0));
            void Pair(int flag, ref int pending)
            {
                if ((match.Length & flag) == 0) return;
                if (pending >= 0 && close)
                {
                    var start = markers[pending];
                    markers[pending] = (start.Start, start.Length, start.Mask | flag);
                    markers[index] = (left, match.Length, markers[index].Mask | flag);
                    pending = -1;
                }
                else if (open) pending = index;
            }
            Pair(Italic, ref italic);
            Pair(Bold, ref bold);
        }
        int cursor = 0, style = 0;
        foreach (var marker in markers)
        {
            if (marker.Mask == 0) continue;
            if (marker.Start > cursor) yield return (source[cursor..marker.Start], style);
            style ^= marker.Mask;
            cursor = marker.Start + marker.Mask;
        }
        if (cursor < source.Length) yield return (source[cursor..], style);
    }

    internal static string Plain(string source, bool symbols = true)
    {
        string text = NotePicture.Placeholder.Replace(source, "[图片]");
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        var result = new StringBuilder();
        for (int i = 0; i < lines.Length; i++)
        {
            if (i != 0) result.Append("\r\n");
            var (kind, content) = Line(lines[i]);
            if (symbols) result.Append(kind switch
            {
                Bullet => "•  ", Checked => "☑  ", Task => "☐  ", Divider => "────────", _ => ""
            });
            if (kind == Code) result.Append(content);
            else foreach (var (value, _) in Spans(content)) result.Append(value);
        }
        return result.ToString();
    }
}
