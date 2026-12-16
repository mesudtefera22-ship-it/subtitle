using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace SubtitleOverlay.Core;

public sealed record TextRun(string Text, bool Bold, bool Italic, bool Underline, string? Color);

public sealed class SubtitleCue
{
    public TimeSpan Start { get; init; }
    public TimeSpan End { get; init; }
    public IReadOnlyList<TextRun> Runs { get; init; } = Array.Empty<TextRun>();
    public string PlainText => string.Concat(Runs.Select(r => r.Text));
}

public sealed class SubtitleTrack
{
    public IReadOnlyList<SubtitleCue> Cues { get; }
    private readonly TimeSpan _maxDuration;

    public SubtitleTrack(IEnumerable<SubtitleCue> cues)
    {
        Cues = cues.OrderBy(c => c.Start).ToList();   // OrderBy is stable
        _maxDuration = Cues.Count == 0 ? TimeSpan.Zero : Cues.Max(c => c.End - c.Start);
    }

    /// <summary>All cues visible at time t (Start &lt;= t &lt; End), in start order, de-duplicated by text.</summary>
    public IReadOnlyList<SubtitleCue> GetActive(TimeSpan t)
    {
        if (Cues.Count == 0) return Array.Empty<SubtitleCue>();
        int lo = 0, hi = Cues.Count;                      // first index with Start > t
        while (lo < hi) { int mid = (lo + hi) / 2; if (Cues[mid].Start <= t) lo = mid + 1; else hi = mid; }
        var found = new List<SubtitleCue>();
        for (int i = lo - 1; i >= 0 && Cues[i].Start >= t - _maxDuration; i--)
            if (t < Cues[i].End) found.Add(Cues[i]);
        found.Reverse();
        return found.GroupBy(c => c.PlainText).Select(g => g.First()).ToList();
    }
}

public static class SubtitleParser
{
    public static SubtitleTrack Parse(string content)
    {
        content = content.TrimStart('\uFEFF').Replace("\r\n", "\n").Replace('\r', '\n');
        var head = content.TrimStart();
        IEnumerable<SubtitleCue> cues;
        if (head.StartsWith("WEBVTT", StringComparison.Ordinal)) cues = ParseTimed(content, isVtt: true);
        else if (content.Contains("[Events]", StringComparison.OrdinalIgnoreCase)) cues = ParseAss(content);
        else cues = ParseTimed(content, isVtt: false);
        return new SubtitleTrack(cues.Where(c => c.Runs.Count > 0 && c.End > c.Start));
    }

    // ---------- time ----------
    public static bool TryParseTime(string s, out TimeSpan result)
    {
        result = default;
        s = s.Trim();
        if (s.Length == 0) return false;
        var parts = s.Split(':');
        if (parts.Length is < 2 or > 3) { if (parts.Length == 1 && double.TryParse(s.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var secs)) { result = TimeSpan.FromSeconds(secs); return true; } return false; }
        var secPart = parts[^1].Replace(',', '.');
        if (!double.TryParse(secPart, NumberStyles.Float, CultureInfo.InvariantCulture, out var sec)) return false;
        if (!int.TryParse(parts[^2], out var min)) return false;
        int hr = 0;
        if (parts.Length == 3 && !int.TryParse(parts[0], out hr)) return false;
        result = TimeSpan.FromHours(hr) + TimeSpan.FromMinutes(min) + TimeSpan.FromSeconds(sec);
        return true;
    }

    // ---------- SRT / VTT ----------
    private static List<SubtitleCue> ParseTimed(string content, bool isVtt)
    {
        var lines = content.Split('\n');
        var list = new List<SubtitleCue>();
        for (int i = 0; i < lines.Length; i++)
        {
            int arrow = lines[i].IndexOf("-->", StringComparison.Ordinal);
            if (arrow < 0) continue;
            var left = lines[i][..arrow];
            var right = lines[i][(arrow + 3)..].Trim().Split(' ', '\t')[0];
            if (!TryParseTime(left, out var start) || !TryParseTime(right, out var end)) continue;
            var text = new List<string>();
            int j = i + 1;
            for (; j < lines.Length && lines[j].Trim().Length > 0; j++)
            {
                if (lines[j].Contains("-->")) break;
                text.Add(lines[j]);
            }
            // missing blank line between cues: last collected line is the next cue's index number
            if (j < lines.Length && lines[j].Contains("-->") && text.Count > 0 && text[^1].Trim().All(char.IsDigit)) text.RemoveAt(text.Count - 1);
            list.Add(new SubtitleCue { Start = start, End = end, Runs = BuildRuns(string.Join("\n", text)) });
            i = j - 1;
        }
        return list;
    }

    // ---------- ASS / SSA ----------
    private static List<SubtitleCue> ParseAss(string content)
    {
        var list = new List<SubtitleCue>();
        bool inEvents = false;
        string[] fmt = Array.Empty<string>();
        int iStart = 1, iEnd = 2, iText = 9;
        foreach (var raw in content.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('[')) { inEvents = line.Equals("[Events]", StringComparison.OrdinalIgnoreCase); continue; }
            if (!inEvents) continue;
            if (line.StartsWith("Format:", StringComparison.OrdinalIgnoreCase))
            {
                fmt = line[7..].Split(',').Select(x => x.Trim()).ToArray();
                iStart = Array.FindIndex(fmt, x => x.Equals("Start", StringComparison.OrdinalIgnoreCase));
                iEnd = Array.FindIndex(fmt, x => x.Equals("End", StringComparison.OrdinalIgnoreCase));
                iText = Array.FindIndex(fmt, x => x.Equals("Text", StringComparison.OrdinalIgnoreCase));
            }
            else if (line.StartsWith("Dialogue:", StringComparison.OrdinalIgnoreCase))
            {
                int n = fmt.Length > 0 ? fmt.Length : 10;
                var f = line[9..].TrimStart().Split(new[] { ',' }, n);
                if (iStart < 0 || iEnd < 0 || iText < 0 || f.Length <= Math.Max(iText, Math.Max(iStart, iEnd))) continue;
                if (!TryParseTime(f[iStart], out var s) || !TryParseTime(f[iEnd], out var e)) continue;
                var text = f[iText].Replace("\\N", "\n").Replace("\\n", "\n").Replace("\\h", " ");
                if (Regex.IsMatch(text, @"\\p[1-9]")) continue;       // vector drawing, not text
                list.Add(new SubtitleCue { Start = s, End = e, Runs = BuildRuns(text) });
            }
        }
        return list;
    }

    // ---------- inline formatting ----------
    private static readonly Regex TokenRx = new(@"<[^>]*>|\{[^}]*\}", RegexOptions.Compiled);
    private static readonly Regex AssTagRx = new(@"\\(?<t>[ibu])(?<v>[01])(?![0-9])|\\(?:1?c)&H(?<c>[0-9A-Fa-f]{1,6})&|\\(?<r>r)(?![a-zA-Z])", RegexOptions.Compiled);
    private static readonly Regex FontColorRx = new(@"color\s*=\s*[""']?(?<c>#?[0-9A-Za-z]+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static IReadOnlyList<TextRun> BuildRuns(string text)
    {
        bool b = false, i = false, u = false; string? color = null;
        var runs = new List<TextRun>(); var sb = new StringBuilder();
        void Flush() { if (sb.Length > 0) { runs.Add(new TextRun(sb.ToString(), b, i, u, color)); sb.Clear(); } }
        void Add(string s) => sb.Append(WebUtility.HtmlDecode(s));

        int last = 0;
        foreach (Match m in TokenRx.Matches(text))
        {
            Add(text[last..m.Index]); last = m.Index + m.Length;
            var tok = m.Value;
            if (tok[0] == '<')
            {
                var name = Regex.Match(tok, @"^</?\s*([a-zA-Z]+)").Groups[1].Value.ToLowerInvariant();
                bool closing = tok.StartsWith("</");
                if (name is "i" or "b" or "u" or "font")
                {
                    Flush();
                    if (name == "i") i = !closing; else if (name == "b") b = !closing; else if (name == "u") u = !closing;
                    else color = closing ? null : (FontColorRx.Match(tok) is { Success: true } fm ? NormalizeColor(fm.Groups["c"].Value) : color);
                }
            }
            else
            {
                foreach (Match t in AssTagRx.Matches(tok))
                {
                    Flush();
                    if (t.Groups["t"].Success) { bool on = t.Groups["v"].Value == "1"; switch (t.Groups["t"].Value) { case "i": i = on; break; case "b": b = on; break; default: u = on; break; } }
                    else if (t.Groups["c"].Success) { var bgr = t.Groups["c"].Value.PadLeft(6, '0'); color = "#" + bgr[4..6] + bgr[2..4] + bgr[0..2]; }
                    else { b = i = u = false; color = null; }
                }
            }
        }
        Add(text[last..]);
        Flush();
        // trim outer whitespace
        if (runs.Count > 0) { runs[0] = runs[0] with { Text = runs[0].Text.TrimStart() }; runs[^1] = runs[^1] with { Text = runs[^1].Text.TrimEnd() }; }
        return runs.Where(r => r.Text.Length > 0).ToList();
    }

    private static string? NormalizeColor(string c)
    {
        if (Regex.IsMatch(c, "^#?[0-9A-Fa-f]{6}$")) return "#" + c.TrimStart('#').ToUpperInvariant();
        return c.ToLowerInvariant() switch { "white" => "#FFFFFF", "yellow" => "#FFFF00", "red" => "#FF0000", "green" => "#00FF00", "blue" => "#0000FF", "cyan" => "#00FFFF", "magenta" => "#FF00FF", _ => null };
    }
}

public static class SubtitleLoader
{
    public static SubtitleTrack LoadFile(string path) => SubtitleParser.Parse(Decode(File.ReadAllBytes(path)));

    public static string Decode(byte[] b)
    {
        if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF) return Encoding.UTF8.GetString(b, 3, b.Length - 3);
        if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b, 2, b.Length - 2);
        if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(b, 2, b.Length - 2);
        try { return new UTF8Encoding(false, true).GetString(b); }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(1252).GetString(b);   // legacy ANSI subtitle files
        }
    }
}
