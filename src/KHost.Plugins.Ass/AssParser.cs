using System.Globalization;
using System.Text.RegularExpressions;
using KHost.Abstractions.Models;

namespace KHost.Plugins.Ass;

/// <summary>Reads an Advanced SubStation Alpha (.ass) or SubStation Alpha (.ssa) file.</summary>
/// <remarks>
/// Never throws on a file's content: whatever can't be read is skipped, and a file with nothing
/// usable gives a document with no events.
/// <list type="bullet">
/// <item><c>[Script Info]</c>: <c>PlayResX/Y</c> give the coordinate space (one missing is derived at
/// 4:3 from the other, both missing is the spec's 384x288); <c>WrapStyle: 2</c> makes <c>\n</c> a line
/// break instead of a space.</item>
/// <item><c>[V4+ Styles]</c> / <c>[V4 Styles]</c>: columns are read from the <c>Format:</c> line.
/// <c>PrimaryColour</c> is the sung colour and <c>SecondaryColour</c> the unsung one, as in karaoke.
/// SSA's own alignment numbers (1-3 bottom, 5-7 top, 9-11 middle) are converted to the numpad ones.</item>
/// <item><c>[Events]</c>: the <c>Dialogue:</c> lines, less those whose Effect marks them as Aegisub
/// karaoke-templater machinery (<c>fx</c>, <c>template</c>, <c>code</c>, <c>mixin</c>): the templater
/// writes one such line per syllable per effect over a commented source line, and drawing those would
/// be hundreds of overlapping copies of one lyric. So is a Karaoke Mugen <c>legend</c> line, which
/// names each style's singer rather than being sung. The plain <c>karaoke</c> effect is kept.
/// <c>Comment:</c> lines are not shown, with one exception: when no Dialogue line is left with words,
/// the file is templater output (Karaoke Mugen ships these), and its words are the Comment lines with
/// Effect <c>karaoke</c>, the source lines the templater commented out and marked so. A Comment line
/// with any other Effect (a template, code, or none: a line its author switched off) is never words.
/// Lines that are nothing but drawings, or empty, are dropped, and so is an exact duplicate (same
/// time, text, place and singer), as layered shadow copies are.</item>
/// <item>In a file written for Aegisub's karaoke templater, furigana (<c>base|reading</c>) shows only
/// its base, and a <c>#</c> syllable lengthens the one before it (see <see cref="AssText"/>).</item>
/// <item><c>[Fonts]</c>, <c>[Graphics]</c> and unknown sections are ignored.</item>
/// </list>
/// </remarks>
internal static partial class AssParser
{
    internal const double DefaultPlayResX = 384;
    internal const double DefaultPlayResY = 288;

    /// <summary>A line with an end at or before its start is still shown this long.</summary>
    internal const double MinimumEventSeconds = 2;

    private const double LargestPlayRes = 20_000;

    private static readonly string[] StyleFormatV4Plus =
    [
        "name", "fontname", "fontsize", "primarycolour", "secondarycolour", "outlinecolour", "backcolour",
        "bold", "italic", "underline", "strikeout", "scalex", "scaley", "spacing", "angle", "borderstyle",
        "outline", "shadow", "alignment", "marginl", "marginr", "marginv", "encoding",
    ];

    private static readonly string[] StyleFormatV4 =
    [
        "name", "fontname", "fontsize", "primarycolour", "secondarycolour", "tertiarycolour", "backcolour",
        "bold", "italic", "borderstyle", "outline", "shadow", "alignment", "marginl", "marginr", "marginv",
        "alphalevel", "encoding",
    ];

    private static readonly string[] EventFormatDefault =
        ["layer", "start", "end", "style", "name", "marginl", "marginr", "marginv", "effect", "text"];

    private static readonly string[] TemplaterEffects = ["fx", "template", "code", "mixin"];

    /// <summary>Effects that mark a Dialogue line as something other than words to sing: Karaoke
    /// Mugen's <c>legend</c>, which names each style's singer at the start of a song
    /// (<c>Main | Backing</c>).</summary>
    private static readonly string[] NotLyricEffects = ["legend"];

    /// <summary>The Effect Aegisub's templater gives the source line it commented out.</summary>
    private const string KaraokeSourceEffect = "karaoke";

    private static readonly AssStyle DefaultStyle = new("Default", 20, null, null, 2, 10, 10, 10);

    [GeneratedRegex(@"^(\d{1,4}):(\d{1,2}):(\d{1,2})(?:[.:](\d{1,3}))?$")]
    private static partial Regex Time();

    public static AssDocument Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var section = "";
        var legacyStyles = false;
        double? resX = null, resY = null;
        var wrapStyle = 0;

        string[]? styleFormat = null;
        string[]? eventFormat = null;
        var styles = new Dictionary<string, AssStyle>(StringComparer.OrdinalIgnoreCase);
        var dialogues = new List<string>();
        var comments = new List<string>();

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim().TrimStart('\uFEFF');
            if (line.Length == 0 || line[0] == ';' || line.StartsWith("!:", StringComparison.Ordinal)) continue;

            if (line[0] == '[' && line[^1] == ']')
            {
                section = line[1..^1].Trim().ToLowerInvariant();
                legacyStyles = section == "v4 styles";
                continue;
            }

            var colon = line.IndexOf(':');
            if (colon <= 0) continue;

            var key = line[..colon].Trim().ToLowerInvariant();
            var value = line[(colon + 1)..].TrimStart();

            switch (section)
            {
                case "script info":
                    switch (key)
                    {
                        case "playresx": resX = Dimension(value); break;
                        case "playresy": resY = Dimension(value); break;
                        case "wrapstyle": int.TryParse(value.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out wrapStyle); break;
                    }

                    break;

                case "v4+ styles" or "v4 styles" or "v4 styles+":
                    if (key == "format") styleFormat = Columns(value);
                    else if (key == "style" && ParseStyle(value, styleFormat ?? (legacyStyles ? StyleFormatV4 : StyleFormatV4Plus), legacyStyles) is { } style)
                        styles[style.Name] = style;
                    break;

                case "events":
                    if (key == "format") eventFormat = Columns(value);
                    else if (key == "dialogue") dialogues.Add(value);
                    else if (key == "comment") comments.Add(value);
                    break;
            }
        }

        var (width, height) = PlayRes(resX, resY);
        var format = eventFormat ?? EventFormatDefault;

        var newlineBreaks = wrapStyle == 2;
        var templated = IsWrittenForTheTemplater(dialogues, comments, format);
        var events = Events(dialogues, format, styles, newlineBreaks, templated, IsLyricEffect);

        // Templater output: every Dialogue is a generated effect line, and the words are the source
        // lines the templater commented out.
        if (events.Count == 0)
            events = Events(comments, format, styles, newlineBreaks, templated, effect => FirstWord(effect) == KaraokeSourceEffect);

        return new AssDocument(width, height, events);
    }

    /// <summary>The lines of <paramref name="values"/> whose Effect <paramref name="shown"/> accepts and
    /// that have words, in file order, each exact duplicate once.</summary>
    private static List<AssEvent> Events(List<string> values, string[] format, Dictionary<string, AssStyle> styles, bool newlineBreaks, bool furigana, Func<string?, bool> shown)
    {
        var events = new List<AssEvent>();
        var seen = new HashSet<string>();

        foreach (var value in values)
        {
            AssEvent? parsed;
            try
            {
                parsed = ParseEvent(value, format, styles, newlineBreaks, furigana, shown);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // One bad line must not cost the song its words.
                continue;
            }

            if (parsed is null) continue;

            var key = string.Join('\u0001', parsed.StartSeconds, parsed.EndSeconds, parsed.Voice, parsed.PosX, parsed.PosY, parsed.Alignment,
                string.Join('\n', parsed.Lines.Select(l => string.Concat(l.Select(s => s.Text)))));
            if (seen.Add(key)) events.Add(parsed);
        }

        return events;
    }

    /// <summary>Whether the file is written for Aegisub's karaoke templater: it holds templates or
    /// templater code, the karaoke lines the templater commented out, or the lines it generated.
    /// Only there is <c>base|reading</c> furigana rather than text: the templater draws the reading;
    /// a plain renderer, libass included, draws the pipe.</summary>
    private static bool IsWrittenForTheTemplater(List<string> dialogues, List<string> comments, string[] format)
    {
        string EffectOf(string value) => FirstWord(Field(value.Split(',', format.Length), format, "effect"));

        return comments.Any(c => EffectOf(c) is "template" or "code" or "mixin" or KaraokeSourceEffect)
            || dialogues.Any(d => EffectOf(d) == "fx");
    }

    /// <summary>The coordinate space: both sizes when given, one derived from the other at 4:3, or the
    /// spec's 384x288 when neither is.</summary>
    internal static (double Width, double Height) PlayRes(double? x, double? y) => (x, y) switch
    {
        (null, null) => (DefaultPlayResX, DefaultPlayResY),
        ({ } w, null) => (w, Math.Round(w * 3 / 4)),
        (null, { } h) => (Math.Round(h * 4 / 3), h),
        ({ } w, { } h) => (w, h),
    };

    private static double? Dimension(string value)
        => double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d is > 0 and <= LargestPlayRes ? d : null;

    private static string[] Columns(string format)
        => [.. format.Split(',').Select(c => c.Trim().ToLowerInvariant())];

    private static int IndexOf(string[] format, params string[] names)
    {
        foreach (var name in names)
        {
            var at = Array.IndexOf(format, name);
            if (at >= 0) return at;
        }

        return -1;
    }

    private static string? Field(string[] parts, string[] format, params string[] names)
    {
        var at = IndexOf(format, names);
        return at >= 0 && at < parts.Length ? parts[at].Trim() : null;
    }

    private static double Number(string? text, double fallback)
        => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) ? d : fallback;

    private static AssStyle? ParseStyle(string value, string[] format, bool legacy)
    {
        var parts = value.Split(',');
        var name = NormalizeStyleName(Field(parts, format, "name"));
        if (name.Length == 0) return null;

        var alignment = int.TryParse(Field(parts, format, "alignment"), NumberStyles.None, CultureInfo.InvariantCulture, out var a)
            ? (legacy ? FromLegacyAlignment(a) : a is >= 1 and <= 9 ? a : null)
            : null;

        var size = Number(Field(parts, format, "fontsize"), DefaultStyle.FontSize);

        return new AssStyle(
            name,
            size > 0 ? size : DefaultStyle.FontSize,
            ParseColor(Field(parts, format, "primarycolour", "primarycolor")),
            ParseColor(Field(parts, format, "secondarycolour", "secondarycolor")),
            alignment ?? DefaultStyle.Alignment,
            Math.Max(0, Number(Field(parts, format, "marginl"), DefaultStyle.MarginL)),
            Math.Max(0, Number(Field(parts, format, "marginr"), DefaultStyle.MarginR)),
            Math.Max(0, Number(Field(parts, format, "marginv"), DefaultStyle.MarginV)));
    }

    private static string NormalizeStyleName(string? name) => (name ?? "").Trim().TrimStart('*');

    /// <summary>SSA's alignment (1-3 bottom, 5-7 top, 9-11 middle; left, centre, right within each)
    /// as the numpad number ASS uses, or null when it is none of those.</summary>
    internal static int? FromLegacyAlignment(int legacy) => legacy switch
    {
        >= 1 and <= 3 => legacy,
        >= 5 and <= 7 => legacy + 2,
        >= 9 and <= 11 => legacy - 5,
        _ => null,
    };

    private static AssEvent? ParseEvent(string value, string[] format, Dictionary<string, AssStyle> styles, bool newlineBreaks, bool furigana, Func<string?, bool> shown)
    {
        var textAt = IndexOf(format, "text");
        var startAt = IndexOf(format, "start");
        var endAt = IndexOf(format, "end");
        if (textAt < 0 || startAt < 0 || endAt < 0) return null;

        // The text is last and may hold commas, so only the columns before it are split off.
        var parts = value.Split(',', format.Length);
        if (parts.Length <= Math.Max(textAt, Math.Max(startAt, endAt))) return null;

        if (!shown(Field(parts, format, "effect"))) return null;

        if (!TryTime(parts[startAt], out var start) || !TryTime(parts[endAt], out var end)) return null;
        if (end <= start) end = start + MinimumEventSeconds;

        var styleName = NormalizeStyleName(Field(parts, format, "style"));
        var style = styles.GetValueOrDefault(styleName) ?? styles.GetValueOrDefault("Default") ?? DefaultStyle;

        var result = AssText.Parse(parts[textAt], end - start, newlineBreaks, furigana);
        if (result.Lines.Count == 0) return null;

        var lines = result.Lines
            .Select(line => (IReadOnlyList<AssSyllable>)[.. line.Select(s => s with { StartSeconds = start + s.StartSeconds, EndSeconds = start + s.EndSeconds })])
            .ToList();

        // An event's own margin replaces the style's only when it isn't zero.
        double Margin(string column, double styled) => Number(Field(parts, format, column), 0) is var m and > 0 ? m : styled;

        var voice = Field(parts, format, "name", "actor");

        var size = result.FontSize is > 0 ? result.FontSize.Value : style.FontSize;

        return new AssEvent(
            start,
            end,
            string.IsNullOrEmpty(voice) ? null : voice,
            result.Alignment ?? style.Alignment,
            size,
            Margin("marginl", style.MarginL),
            Margin("marginr", style.MarginR),
            Margin("marginv", style.MarginV),
            result.PosX,
            result.PosY,
            result.Primary ?? style.Primary,
            result.Secondary ?? style.Secondary,
            lines);
    }

    /// <summary>Whether a Dialogue line with this Effect is words to sing: not templater machinery,
    /// nor a legend.</summary>
    private static bool IsLyricEffect(string? effect)
        => FirstWord(effect) is var first && !TemplaterEffects.Contains(first) && !NotLyricEffects.Contains(first);

    /// <summary>An Effect's first word in lower case (<c>template</c> of <c>template pre-line all</c>),
    /// or empty for none.</summary>
    private static string FirstWord(string? effect)
        => string.IsNullOrWhiteSpace(effect)
            ? ""
            : (effect.Split([' ', ';'], 2, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "").ToLowerInvariant();

    /// <summary>A <c>h:mm:ss.cc</c> time. The hundredths may be missing or have up to three digits.</summary>
    internal static bool TryTime(string text, out double seconds)
    {
        seconds = 0;
        if (Time().Match(text.Trim()) is not { Success: true } m) return false;

        seconds = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * 3600
            + int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) * 60
            + int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);

        if (m.Groups[4].Success)
            seconds += double.Parse("0." + m.Groups[4].Value, CultureInfo.InvariantCulture);

        return true;
    }

    /// <summary>A colour as <c>&amp;HAABBGGRR&amp;</c>, <c>&amp;HBBGGRR&amp;</c> (hex, the alpha dropped), or SSA's
    /// decimal number of the same bytes. Null when it is neither.</summary>
    internal static LyricColor? ParseColor(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        var t = text.Trim();
        uint value;

        if (t.StartsWith("&H", StringComparison.OrdinalIgnoreCase) || t.StartsWith('H') || t.StartsWith('h'))
        {
            var hex = t.TrimStart('&')[1..].TrimEnd('&');
            if (hex.Length is 0 or > 8 || !uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value)) return null;
        }
        else
        {
            if (!long.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
                || number is < int.MinValue or > uint.MaxValue) return null;

            value = unchecked((uint)number);
        }

        return new LyricColor((byte)(value & 0xFF), (byte)((value >> 8) & 0xFF), (byte)((value >> 16) & 0xFF));
    }
}
