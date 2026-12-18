using System.Text.RegularExpressions;
using KHost.Abstractions.Models;

namespace KHost.Plugins.Ass;

/// <summary>Turns an ASS document into the host's <see cref="TimedLyrics"/>: one page per Dialogue,
/// placed where the file places it.</summary>
/// <remarks>
/// <para><b>Bounds</b> are the file's PlayRes, so a <c>\pos</c> or a margin means what it says.</para>
/// <para><b>Page window</b> is the Dialogue's own start and end (or its last syllable, when that is
/// later). The file's author chose when a line appears; nothing is shown early or held late here.</para>
/// <para><b>Placement</b> follows the style's alignment and margins, or <c>\pos</c>/<c>\an</c>
/// overrides, in PlayRes space. Each line gets a box whose height makes the screen draw at the
/// style's font size (the screen draws at 0.82 of the box height) and whose width is the room the
/// file gives it: between the margins, or for a <c>\pos</c> from the anchor to the frame's edge
/// (both edges, evenly, for a centred one), so the anchor stays at the edge or centre the line is
/// aligned to. The line's horizontal alignment (left, centre, right) becomes
/// <see cref="LyricLine.Alignment"/> (<c>Start</c>, <c>Center</c>, <c>End</c>, mirrored in a
/// right-to-left song), and the screen places the words in the box by it. How wide the words draw is
/// never guessed: the screens' fonts differ, CJK most. A <c>\N</c> break is a separate line in the
/// same page, stacked from the anchor. Lines that have no <c>\pos</c> and are up at the same time are
/// kept off each other the way libass does it (shifted up from a bottom or middle alignment, down
/// from a top one); with no width to go on, two such lines on one row are kept apart whichever side
/// each is aligned to. A positioned line is where it says, however it overlaps.</para>
/// <para><b>Count-ins</b> are drawn over the first line of a page that follows eight or more seconds
/// with nothing sung.</para>
/// </remarks>
internal static partial class AssLayout
{
    /// <summary>A silence this long before a line gets a count-in bar.</summary>
    internal const double CountInGapSeconds = 8;

    /// <summary>How long the count-in runs before the first word.</summary>
    internal const double CountInSeconds = 3;

    /// <summary>The screen draws text at this fraction of a box's height.</summary>
    private const double FontPerBoxHeight = 0.82;

    [GeneratedRegex(@"[\p{IsHebrew}\p{IsArabic}]")]
    private static partial Regex RightToLeftLetter();

    private sealed record Placed(AssEvent Event, double From, double Until, double LineHeight, double Top, double Left, double Width, LyricAlignment Alignment)
    {
        public double Right => Left + Width;
    }

    public static TimedLyrics? Lay(AssDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var events = document.Events.Where(e => e.Lines.Count > 0).OrderBy(e => e.StartSeconds).ToList();
        if (events.Count == 0) return null;

        double width = document.PlayResX, height = document.PlayResY;
        var rightToLeft = events.Any(e => e.Lines.Any(l => l.Any(s => RightToLeftLetter().IsMatch(s.Text))));

        var placed = new List<Placed>(events.Count);
        var staying = new List<Placed>();

        foreach (var e in events)
        {
            var from = e.StartSeconds;
            var until = Math.Max(e.EndSeconds, e.LastSyllableSeconds);

            var box = Place(e, width, height, from, until, rightToLeft);

            if (!e.HasPosition)
            {
                box = Unstack(box, staying, height);
                staying.Add(box);
            }

            placed.Add(box);
        }

        var pages = placed.Select(p => Page(p)).OrderBy(p => p.ShowFromSeconds).ToList();

        var lastEnd = placed.Max(p => p.Until);

        return new TimedLyrics
        {
            DurationSeconds = lastEnd + 1,
            Bounds = new LyricBox(0, 0, width, height),
            Pages = pages,
            CountIns = CountIns(placed, width, height),
            IsRightToLeft = rightToLeft,
        };
    }

    private static LyricPage Page(Placed p) => new()
    {
        ShowFromSeconds = p.From,
        ShowUntilSeconds = p.Until,
        Active = p.Event.Active,
        Inactive = p.Event.Inactive,
        Voice = p.Event.Voice,
        Lines =
        [
            .. p.Event.Lines.Select((line, i) => new LyricLine
            {
                Position = new LyricBox(p.Left, p.Top + i * p.LineHeight, p.Width, p.LineHeight),
                Alignment = p.Alignment,
                Syllables = [.. line.Select(s => new LyricSyllable(s.StartSeconds, s.EndSeconds, s.Text))],
            }),
        ],
    };

    /// <summary>Where an event's block of lines goes before any collision is resolved.</summary>
    private static Placed Place(AssEvent e, double width, double height, double from, double until, bool rightToLeft)
    {
        var font = Math.Clamp(e.FontSize, 1, height);
        var lineHeight = font / FontPerBoxHeight;
        var blockHeight = lineHeight * e.Lines.Count;

        var column = (e.Alignment - 1) % 3;   // 0 left, 1 centre, 2 right
        var row = (e.Alignment - 1) / 3;      // 0 bottom, 1 middle, 2 top

        double left, room;

        if (e.HasPosition)
        {
            // From the anchor to the frame, the anchor kept where the alignment puts it.
            var anchorX = Math.Clamp(e.PosX!.Value, 0, width);
            var half = Math.Min(anchorX, width - anchorX);
            (left, room) = column switch
            {
                0 => (anchorX, width - anchorX),
                1 => (anchorX - half, 2 * half),
                _ => (0, anchorX),
            };
        }
        else
        {
            (left, room) = (e.MarginL, width - e.MarginL - e.MarginR);
        }

        // An anchor on the frame's edge, or margins that meet, leave no room: the line still gets
        // one letter's worth, on the side its alignment holds, and stays inside the frame.
        var least = Math.Min(width, lineHeight);
        if (room < least)
        {
            left = column switch { 0 => left, 1 => left + room / 2 - least / 2, _ => left + room - least };
            room = least;
        }

        left = Math.Clamp(left, 0, Math.Max(0, width - room));

        var anchorY = e.HasPosition
            ? e.PosY!.Value
            : row switch { 0 => height - e.MarginV, 1 => height / 2, _ => e.MarginV };

        var top = row switch { 0 => anchorY - blockHeight, 1 => anchorY - blockHeight / 2, _ => anchorY };
        top = Math.Clamp(top, 0, Math.Max(0, height - blockHeight));

        return new Placed(e, from, until, lineHeight, top, left, room, Alignment(column, rightToLeft));
    }

    /// <summary>A line's place across its box, read in the song's direction: left is where a
    /// left-to-right line starts and a right-to-left one ends.</summary>
    private static LyricAlignment Alignment(int column, bool rightToLeft) => column switch
    {
        0 => rightToLeft ? LyricAlignment.End : LyricAlignment.Start,
        1 => LyricAlignment.Center,
        _ => rightToLeft ? LyricAlignment.Start : LyricAlignment.End,
    };

    /// <summary>Moves a block clear of the unpositioned blocks already up at the same time, away from
    /// the edge its alignment is anchored to.</summary>
    private static Placed Unstack(Placed box, List<Placed> staying, double height)
    {
        var blockHeight = box.LineHeight * box.Event.Lines.Count;
        var top = box.Top;
        var up = box.Event.Alignment <= 6;

        for (var attempt = 0; attempt < 64; attempt++)
        {
            var hit = staying.FirstOrDefault(o => o.From < box.Until && box.From < o.Until
                && o.Left < box.Right && box.Left < o.Right
                && o.Top < top + blockHeight - 0.5 && top + 0.5 < o.Top + o.LineHeight * o.Event.Lines.Count);
            if (hit is null) break;

            var next = up ? hit.Top - blockHeight : hit.Top + hit.LineHeight * hit.Event.Lines.Count;
            if (next < 0 || next + blockHeight > height) break;

            top = next;
        }

        if (top == box.Top) return box;

        // Neighbours can never have "moved" in the middle of a line: all its lines shift together.
        return box with { Top = top };
    }

    /// <summary>A bar over the top of the first page after each long silence.</summary>
    private static List<LyricCountIn> CountIns(List<Placed> placed, double width, double height)
    {
        var bars = new List<LyricCountIn>();
        var silenceFrom = 0.0;

        foreach (var p in placed.OrderBy(p => p.Event.FirstSyllableSeconds))
        {
            var first = p.Event.FirstSyllableSeconds;

            if (first - silenceFrom >= CountInGapSeconds)
            {
                var barHeight = height / 30;
                var barWidth = width * 0.3125;

                bars.Add(new LyricCountIn
                {
                    StartSeconds = first - CountInSeconds,
                    EndSeconds = first,
                    Position = new LyricBox((width - barWidth) / 2, Math.Max(0, p.Top - barHeight * 2), barWidth, barHeight),
                    StepSeconds = 1,
                    Steps = (int)CountInSeconds,
                });
            }

            silenceFrom = Math.Max(silenceFrom, p.Event.LastSyllableSeconds);
        }

        return bars;
    }
}
