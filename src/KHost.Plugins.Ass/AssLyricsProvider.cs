using System.Text;
using KHost.Abstractions.Models;
using KHost.Abstractions.Services;
using KHost.Common.Media;

namespace KHost.Plugins.Ass;

/// <summary>Hands KHost the words from an .ass or .ssa file sitting beside a song (<c>song.mp3</c> +
/// <c>song.ass</c>), or an .ssa when there is no .ass.</summary>
/// <remarks>Only plain audio and video files are claimed. A CD+G song's words are its picture, so
/// an .ass or .ssa beside one (or beside the audio half of an MP3+G pair) is left alone rather than drawn
/// over it.</remarks>
public sealed class AssLyricsProvider : ITimedLyricsProvider
{
    /// <summary>A karaoke script is tens of kilobytes; one carrying a templater's per-syllable effect
    /// lines can reach a few megabytes (those lines are skipped, but still read). Anything past this
    /// is not a lyrics file.</summary>
    internal const long LargestFile = 4 * 1024 * 1024;

    /// <summary>The files claimed beside a song, in order of preference.</summary>
    private static readonly string[] Sidecars = [".ass", ".ssa"];

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly HashSet<string> PlainMedia = new(
        MediaFormats.AudioExtensions.Concat(MediaFormats.VideoExtensions),
        StringComparer.OrdinalIgnoreCase);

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
    public bool CanProvide(string filePath)
    {
        if (string.IsNullOrEmpty(filePath) || !PlainMedia.Contains(Path.GetExtension(filePath)))
            return false;

        if (MediaFormats.FindKaraokeGraphics(filePath) is not null)
            return false;

        return FindAss(filePath) is not null;
    }

    /// <inheritdoc />
    public async Task<TimedLyrics?> GetTimedLyricsAsync(string filePath, CancellationToken cancellationToken = default)
    {
        if (FindAss(filePath) is not { } ass) return null;

        var info = new FileInfo(ass);
        if (info.Length is 0 or > LargestFile) return null;

        var bytes = await File.ReadAllBytesAsync(ass, cancellationToken).ConfigureAwait(false);

        try
        {
            return AssLayout.Lay(AssParser.Parse(Decode(bytes)));
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            // A file that defeats the parser is a song with no words, not a failed song.
            return null;
        }
    }

    /// <summary>The subtitle file beside <paramref name="mediaPath"/>: its <c>.ass</c>, else its
    /// <c>.ssa</c>, matching the name in any case.</summary>
    internal static string? FindAss(string mediaPath)
    {
        foreach (var extension in Sidecars)
        {
            var exact = Path.ChangeExtension(mediaPath, extension);
            if (File.Exists(exact)) return exact;
        }

        // Windows and macOS disks already match names in any case. Only a case-sensitive one
        // (Linux) can hold Song.ASS beside Song.mp4, and only there is the folder listed.
        if (!OperatingSystem.IsLinux()) return null;

        var directory = Path.GetDirectoryName(mediaPath);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) return null;

        var stem = Path.GetFileNameWithoutExtension(mediaPath);
        var candidates = Directory.EnumerateFiles(directory, stem + ".*", new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }).ToList();

        foreach (var extension in Sidecars)
        {
            var found = candidates.FirstOrDefault(f => string.Equals(Path.GetExtension(f), extension, StringComparison.OrdinalIgnoreCase));
            if (found is not null) return found;
        }

        return null;
    }

    /// <summary>UTF-8 (with or without a byte-order mark) or UTF-16 when marked; anything else is
    /// read as Latin-1, which is what older Western tools wrote.</summary>
    internal static string Decode(byte[] bytes)
    {
        if (bytes is [0xEF, 0xBB, 0xBF, ..]) return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes is [0xFF, 0xFE, ..]) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes is [0xFE, 0xFF, ..]) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);

        try { return StrictUtf8.GetString(bytes); }
        catch (DecoderFallbackException) { return Encoding.Latin1.GetString(bytes); }
    }
}
