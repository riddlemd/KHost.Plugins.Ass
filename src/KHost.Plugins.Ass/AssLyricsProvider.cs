using KHost.Abstractions.Models;
using KHost.Abstractions.Services;
using KHost.Common.Lyrics;

namespace KHost.Plugins.Ass;

/// <summary>Hands KHost the words from an .ass or .ssa file sitting beside a song (<c>song.mp3</c> +
/// <c>song.ass</c>), or an .ssa when there is no .ass.</summary>
/// <remarks>Only plain audio and video files are claimed. A CD+G song's words are its picture, so
/// an .ass or .ssa beside one (or beside the audio half of an MP3+G pair) is left alone rather than drawn
/// over it. Both rules are <see cref="LyricSidecar.Find(string, IReadOnlyList{string})"/>'s.</remarks>
public sealed class AssLyricsProvider : ITimedLyricsProvider
{
    /// <summary>A karaoke script is tens of kilobytes; one carrying a templater's per-syllable effect
    /// lines can reach a few megabytes (those lines are skipped, but still read). Anything past this
    /// is not a lyrics file.</summary>
    internal const long LargestFile = 4 * 1024 * 1024;

    /// <summary>The files claimed beside a song, in order of preference.</summary>
    private static readonly string[] Sidecars = [".ass", ".ssa"];

    /// <param name="plugin">Unused. Taken so an older host, which always hands an extension its
    /// plugin's context, can build this; a current host hands it only to a constructor that asks.</param>
    public AssLyricsProvider(IPluginContext plugin)
    {
    }

    /// <summary>For tests: the context is never read.</summary>
    internal AssLyricsProvider()
    {
    }

    /// <inheritdoc />
    public bool CanProvide(string filePath) => LyricSidecar.Find(filePath, Sidecars) is not null;

    /// <inheritdoc />
    public async Task<TimedLyrics?> GetTimedLyricsAsync(string filePath, CancellationToken cancellationToken = default)
    {
        if (LyricSidecar.Find(filePath, Sidecars) is not { } ass) return null;

        if (await LyricSidecar.ReadAsync(ass, LargestFile, cancellationToken).ConfigureAwait(false) is not { } bytes) return null;

        try
        {
            return AssLayout.Lay(AssParser.Parse(LyricText.Decode(bytes)));
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            // A file that defeats the parser is a song with no words, not a failed song.
            return null;
        }
    }
}
