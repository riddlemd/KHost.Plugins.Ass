using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using KHost.Abstractions.Models;
using KHost.Common.Lyrics;

namespace KHost.Plugins.Ass;

/// <summary>What one Dialogue's text field says. Syllable times are seconds from the event's start.</summary>
internal sealed record AssTextResult(
    IReadOnlyList<IReadOnlyList<AssSyllable>> Lines,
    int? Alignment,
    double? PosX,
    double? PosY,
    double? FontSize,
    LyricColor? Primary,
    LyricColor? Secondary);

/// <summary>Reads the text field of a Dialogue line: override blocks, karaoke tags and line breaks.</summary>
/// <remarks>
/// Only what a karaoke screen can use is read from an override block: <c>\k \K \kf \ko</c> (timing),
/// <c>\pos \move</c> (position; a move uses where it starts), <c>\an \a</c> (alignment),
/// <c>\fs</c> (size), <c>\c \1c \2c</c> (sung / unsung colour) and <c>\p</c> (drawing mode, whose
/// "text" is vector commands and is dropped). Everything else, including whatever is inside
/// <c>\t(...)</c>, <c>\clip(...)</c> and the like, is skipped, as is a block with no backslash (a
/// comment). A size or colour counts only before the first visible character; a position or
/// alignment counts wherever it first appears, as in libass.
/// <para>In a file written for Aegisub's karaoke templater, a karaoke-timed line is read the way the
/// templater (karaskel) reads it: <c>base|reading</c> (or a fullwidth <c>｜</c>) is furigana, which the
/// templater draws small above the word, so only the base is shown; and a syllable starting with
/// <c>#</c> (or <c>＃</c>) lengthens the one before it and shows nothing of its own.</para>
/// </remarks>
internal static partial class AssText
{
    private const double MaxKaraokeCentiseconds = 360_000;

    [GeneratedRegex(@"^(kf|ko|k|K)(-?\d+(?:\.\d+)?|-?\.\d+)$")]
    private static partial Regex KaraokeTag();

    [GeneratedRegex(@"^(\d+(?:\.\d+)?)$")]
    private static partial Regex Number();

    private sealed class Segment(double start, double duration)
    {
        public double Start { get; } = start;
        public double Duration { get; } = duration;
        public StringBuilder Text { get; } = new();
    }

    /// <param name="text">The text field, commas and all.</param>
    /// <param name="eventSeconds">How long the line is up: what a line with no karaoke timing is swept over.</param>
    /// <param name="newlineBreaks">Whether <c>\n</c> breaks the line (WrapStyle 2) or reads as a space.</param>
    /// <param name="furigana">Whether the file is written for Aegisub's karaoke templater, whose
    /// furigana and multi-highlight syntax then applies to karaoke-timed text.</param>
    public static AssTextResult Parse(string text, double eventSeconds, bool newlineBreaks, bool furigana = false)
    {
        var segments = new List<Segment>();
        var current = new Segment(0, 0);
        segments.Add(current);

        var anyKaraoke = false;
        var drawing = false;
        var textSeen = false;
        var clock = 0.0;

        int? alignment = null;
        double? posX = null, posY = null, fontSize = null;
        LyricColor? primary = null, secondary = null;

        void Block(string block)
        {
            var at = 0;
            while (at < block.Length)
            {
                var slash = block.IndexOf('\\', at);
                if (slash < 0) return;

                var end = slash + 1;
                while (end < block.Length && block[end] != '\\' && block[end] != '(') end++;

                var tag = block[(slash + 1)..end].Trim();
                string? args = null;

                if (end < block.Length && block[end] == '(')
                {
                    var depth = 0;
                    var r = end;
                    for (; r < block.Length; r++)
                    {
                        if (block[r] == '(') depth++;
                        else if (block[r] == ')' && --depth == 0) break;
                    }

                    args = block[(end + 1)..Math.Min(r, block.Length)];
                    at = r + 1;
                }
                else
                {
                    at = end;
                }

                if (KaraokeTag().Match(tag) is { Success: true } kara && args is null)
                {
                    anyKaraoke = true;
                    var centis = double.Parse(kara.Groups[2].Value, CultureInfo.InvariantCulture);
                    var duration = Math.Clamp(centis, 0, MaxKaraokeCentiseconds) / 100;

                    current = new Segment(clock, duration);
                    segments.Add(current);
                    clock += duration;
                    continue;
                }

                Override(tag, args);
            }
        }

        void Override(string tag, string? args)
        {
            switch (tag)
            {
                case "pos" or "move" when args is not null:
                    if (posX is null && Coordinates(args) is { } xy) (posX, posY) = xy;
                    return;
                case "t" or "clip" or "iclip" or "fad" or "fade" or "org":
                    return;
            }

            if (args is not null) return;

            if (tag.StartsWith("an", StringComparison.Ordinal) && tag.Length == 3 && char.IsAsciiDigit(tag[2]))
            {
                var n = tag[2] - '0';
                if (n is >= 1 and <= 9) alignment ??= n;
            }
            else if (tag.StartsWith('a') && tag.Length is 2 or 3 && int.TryParse(tag.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var legacy)
                     && AssParser.FromLegacyAlignment(legacy) is { } mapped)
            {
                alignment ??= mapped;
            }
            else if (tag.StartsWith("fs", StringComparison.Ordinal) && Number().Match(tag[2..]) is { Success: true } size)
            {
                if (!textSeen) fontSize = double.Parse(size.Value, CultureInfo.InvariantCulture);
            }
            else if (tag.StartsWith('p') && tag.Length > 1 && int.TryParse(tag.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var scale))
            {
                drawing = scale > 0;
            }
            else if (!textSeen && tag.Length > 1 && ColourTag(tag) is { } colour)
            {
                if (colour.Secondary) secondary = colour.Color;
                else primary = colour.Color;
            }
        }

        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];

            if (c == '{' && text.IndexOf('}', i + 1) is var close and >= 0)
            {
                Block(text[(i + 1)..close]);
                i = close + 1;
                continue;
            }

            if (c == '\\' && i + 1 < text.Length && text[i + 1] is 'N' or 'n' or 'h')
            {
                if (!drawing)
                {
                    current.Text.Append(text[i + 1] switch
                    {
                        'N' => '\n',
                        'n' => newlineBreaks ? '\n' : ' ',
                        _ => ' ',
                    });
                }

                i += 2;
                continue;
            }

            if (!drawing)
            {
                var shown = c == '\t' ? ' ' : c;
                if (!char.IsControl(shown))
                {
                    current.Text.Append(shown);
                    if (!char.IsWhiteSpace(shown)) textSeen = true;
                }
            }

            i++;
        }

        var lines = anyKaraoke ? Lines(furigana ? Karaskel(segments) : segments) : Spread(segments[0].Text.ToString(), eventSeconds);

        return new AssTextResult(lines, alignment, posX, posY, fontSize, primary, secondary);
    }

    /// <summary>A line timed only as a whole: its words share the time in proportion to their length,
    /// across every line of the event, as <see cref="LyricSyllables.SpreadByLength"/> shares them.</summary>
    private static List<IReadOnlyList<AssSyllable>> Spread(string text, double seconds)
    {
        var lines = text.Split('\n');
        var letters = lines.Select(Letters).ToArray();
        var total = (double)letters.Sum();

        var result = new List<IReadOnlyList<AssSyllable>>();
        var at = 0.0;
        for (var i = 0; i < lines.Length; i++)
        {
            if (letters[i] == 0) continue;

            // Each line gets its letters' share of the event, then spreads it over its own words.
            var until = at + seconds * letters[i] / total;
            result.Add([.. LyricSyllables.SpreadByLength(at, until, lines[i]).Select(s => new AssSyllable(s.StartSeconds, s.EndSeconds, s.Text))]);
            at = until;
        }

        return result;
    }

    private static int Letters(string line) => line.Count(c => !char.IsWhiteSpace(c));

    /// <summary>Karaoke syllables as Aegisub's karaskel reads them: a syllable whose text (past its
    /// spaces) starts with <c>#</c> or <c>＃</c> is another highlight of the one before, so it adds its
    /// time to that one and its text is dropped; a reading after <c>|</c> or <c>｜</c> is furigana, drawn
    /// apart from the line, and dropped. The text before the first tag never joins.</summary>
    private static List<Segment> Karaskel(List<Segment> segments)
    {
        var result = new List<Segment>(segments.Count);

        foreach (var segment in segments)
        {
            var text = segment.Text.ToString();
            var core = text.Trim(' ', '\t');

            if (result.Count > 0 && core.Length > 0 && core[0] is '#' or '＃')
            {
                var previous = result[^1];
                var joined = new Segment(previous.Start, segment.Start + segment.Duration - previous.Start);
                joined.Text.Append(previous.Text);
                result[^1] = joined;
                continue;
            }

            var pipe = text.IndexOfAny(['|', '｜']);
            if (pipe >= 0)
            {
                // The reading runs to the end of the syllable; a line break after it is still the line's.
                var breakAt = text.IndexOf('\n', pipe);
                var trailing = text.Length - text.TrimEnd(' ', '\t').Length;
                text = text[..pipe] + (breakAt >= 0 ? text[breakAt..] : text[^trailing..]);
            }

            var kept = new Segment(segment.Start, segment.Duration);
            kept.Text.Append(text);
            result.Add(kept);
        }

        return result;
    }

    /// <summary>Splits timed segments into lines at their breaks and tidies each line's spacing.</summary>
    private static List<IReadOnlyList<AssSyllable>> Lines(List<Segment> segments)
    {
        var lines = new List<List<AssSyllable>> { new() };

        foreach (var segment in segments)
        {
            var parts = segment.Text.ToString().Split('\n');
            var length = parts.Sum(p => p.Length);

            var at = segment.Start;
            for (var p = 0; p < parts.Length; p++)
            {
                if (p > 0) lines.Add([]);
                if (parts[p].Length == 0) continue;

                // A piece cut by a break shares the segment's time by its length.
                var span = segment.Duration * parts[p].Length / length;
                lines[^1].Add(new AssSyllable(at, at + span, parts[p]));
                at += span;
            }
        }

        return [.. lines.Select(Tidy).Where(l => l.Count > 0)];
    }

    /// <summary>A piece of nothing but space joins the front of the next piece (it is not sung on its
    /// own), and the line's ends lose their space.</summary>
    private static List<AssSyllable> Tidy(List<AssSyllable> line)
    {
        var tidy = new List<AssSyllable>(line.Count);
        var carried = "";

        foreach (var syllable in line)
        {
            if (string.IsNullOrWhiteSpace(syllable.Text))
            {
                carried += syllable.Text;
                continue;
            }

            tidy.Add(syllable with { Text = carried + syllable.Text });
            carried = "";
        }

        if (tidy.Count > 0)
        {
            tidy[0] = tidy[0] with { Text = tidy[0].Text.TrimStart() };
            tidy[^1] = tidy[^1] with { Text = tidy[^1].Text.TrimEnd() };
        }

        return tidy;
    }

    private static (double X, double Y)? Coordinates(string args)
    {
        var parts = args.Split(',');
        if (parts.Length < 2) return null;

        return double.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
            && double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var y)
            && double.IsFinite(x) && double.IsFinite(y)
            ? (x, y)
            : null;
    }

    private static (LyricColor Color, bool Secondary)? ColourTag(string tag)
    {
        var secondary = tag.StartsWith("2c&", StringComparison.Ordinal);
        if (!secondary && !tag.StartsWith("1c&", StringComparison.Ordinal) && !tag.StartsWith("c&", StringComparison.Ordinal))
            return null;

        return AssParser.ParseColor(tag[(tag.IndexOf('&')..)]) is { } color ? (color, secondary) : null;
    }
}
