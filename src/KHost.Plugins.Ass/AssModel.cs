using KHost.Abstractions.Models;

namespace KHost.Plugins.Ass;

/// <summary>One lit piece of a line as the file times it, in absolute song seconds.</summary>
/// <param name="Text">The piece, carrying the space before it when it has one.</param>
internal sealed record AssSyllable(double StartSeconds, double EndSeconds, string Text);

/// <summary>A style from <c>[V4+ Styles]</c> or <c>[V4 Styles]</c>, reduced to what a karaoke screen uses.</summary>
/// <param name="Primary">The colour of a syllable already sung (karaoke fill).</param>
/// <param name="Secondary">The colour of a syllable not yet reached.</param>
/// <param name="Alignment">Numpad alignment, 1-9 (SSA's legacy numbers already converted).</param>
internal sealed record AssStyle(
    string Name,
    double FontSize,
    LyricColor? Primary,
    LyricColor? Secondary,
    int Alignment,
    double MarginL,
    double MarginR,
    double MarginV);

/// <summary>One shown <c>Dialogue:</c> line: when it is up, who sings it, how it is placed, and its
/// syllables split into lines.</summary>
internal sealed record AssEvent(
    double StartSeconds,
    double EndSeconds,
    string? Voice,
    int Alignment,
    double FontSize,
    double MarginL,
    double MarginR,
    double MarginV,
    double? PosX,
    double? PosY,
    LyricColor? Active,
    LyricColor? Inactive,
    IReadOnlyList<IReadOnlyList<AssSyllable>> Lines)
{
    public bool HasPosition => PosX is not null && PosY is not null;

    public double FirstSyllableSeconds => Lines.Min(l => l[0].StartSeconds);

    public double LastSyllableSeconds => Lines.Max(l => l[^1].EndSeconds);
}

/// <summary>What an ASS/SSA file says that a karaoke screen can use.</summary>
/// <param name="PlayResX">The width the file's coordinates are measured in.</param>
/// <param name="PlayResY">The height the file's coordinates are measured in.</param>
/// <param name="Events">The shown lines that have words, in file order.</param>
internal sealed record AssDocument(double PlayResX, double PlayResY, IReadOnlyList<AssEvent> Events);
