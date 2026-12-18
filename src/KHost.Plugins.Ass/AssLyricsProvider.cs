using KHost.Abstractions.Models;
using KHost.Abstractions.Services;
using KHost.Common.Lyrics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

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

    private readonly ILogger<AssLyricsProvider> _logger;

    /// <param name="plugin">Unused, and still required: the host builds every extension type with
    /// the plugin's context as a given argument, and ActivatorUtilities refuses a constructor that
    /// has nowhere to put one.</param>
    /// <param name="logger">Where a file that cannot be read is reported.</param>
    public AssLyricsProvider(IPluginContext plugin, ILogger<AssLyricsProvider> logger)
    {
        _logger = logger;
    }

    /// <summary>For tests: the context is never read, and nothing is logged.</summary>
    internal AssLyricsProvider()
        : this(null!, NullLogger<AssLyricsProvider>.Instance)
    {
    }

    /// <inheritdoc />
    public bool CanProvide(string filePath) => LyricSidecar.Find(filePath, Sidecars) is not null;

    /// <inheritdoc />
    /// <remarks>Never throws for a file it cannot use: one that cannot be read, or defeats the parser,
    /// is a song with no words rather than a failed song, and is logged as a warning. Only a
    /// cancellation is passed on.</remarks>
    public async Task<TimedLyrics?> GetTimedLyricsAsync(string filePath, CancellationToken cancellationToken = default)
    {
        try
        {
            if (LyricSidecar.Find(filePath, Sidecars) is not { } ass) return null;

            if (await LyricSidecar.ReadAsync(ass, LargestFile, cancellationToken).ConfigureAwait(false) is not { } bytes) return null;

            return AssLayout.Lay(AssParser.Parse(LyricText.Decode(bytes)));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read the subtitles beside '{FilePath}'", filePath);
            return null;
        }
    }
}
