using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace KHost.Plugins.Ass.Tests;

public sealed class AssLyricsProviderTests : IDisposable
{
    private const string Script = "[Script Info]\nPlayResX: 640\nPlayResY: 360\n[Events]\nFormat: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\n";
    private const string Line = "Dialogue: 0,0:00:01.00,0:00:05.00,Default,,0,0,0,,{\\k100}Hello {\\k100}world\n";

    private readonly string _dir = Directory.CreateTempSubdirectory("khost-ass-test-").FullName;
    private readonly AssLyricsProvider _provider = new();

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Touch(string name, string content = "")
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, content);
        return path;
    }

    private static string Words(Abstractions.Models.TimedLyrics lyrics)
        => string.Concat(lyrics.Pages[0].Lines[0].Syllables.Select(s => s.Text));

    // --- claiming ---

    [Fact]
    public void ASongWithAnAssBesideIt_IsClaimed()
    {
        var song = Touch("Song.mp4");
        Touch("Song.ass", Script + Line);

        Assert.True(_provider.CanProvide(song));
    }

    [Fact]
    public void AnAudioSong_IsClaimedToo()
    {
        var song = Touch("Song.mp3");
        Touch("Song.ass", Script + Line);

        Assert.True(_provider.CanProvide(song));
    }

    [Fact]
    public void ASongWithOnlyAnSsa_IsClaimed()
    {
        var song = Touch("Song.mp4");
        Touch("Song.ssa", Script + Line);

        Assert.True(_provider.CanProvide(song));
    }

    [Fact]
    public void ASongWithNoSubtitles_IsNotClaimed()
        => Assert.False(_provider.CanProvide(Touch("Song.mp4")));

    [Fact]
    public void AnUnrelatedFileBesideIt_IsNotClaimed()
    {
        var song = Touch("Song.mp4");
        Touch("Other.ass", Script + Line);
        Touch("Song.srt", "1\n00:00:01,000 --> 00:00:02,000\nHi");

        Assert.False(_provider.CanProvide(song));
    }

    [Fact]
    public void AnEmptyPath_IsNotClaimed()
    {
        Assert.False(_provider.CanProvide(""));
        Assert.False(_provider.CanProvide(null!));
    }

    // A CD+G song's words are its picture; subtitles over it would show them twice.
    [Fact]
    public void TheAudioHalfOfAnMp3PlusG_IsNotClaimed()
    {
        var song = Touch("Song.mp3");
        Touch("Song.cdg");
        Touch("Song.ass", Script + Line);

        Assert.False(_provider.CanProvide(song));
    }

    [Fact]
    public void ACdgOrZipOrSubtitleFileItself_IsNotClaimed()
    {
        Touch("Song.ass", Script + Line);

        Assert.False(_provider.CanProvide(Touch("Song.cdg")));
        Assert.False(_provider.CanProvide(Touch("Song.zip")));
        Assert.False(_provider.CanProvide(Path.Combine(_dir, "Song.ass")));
    }

    [Fact]
    public void AnotherPluginsContainer_IsNotClaimed()
    {
        Touch("Song.ass", Script + Line);

        Assert.False(_provider.CanProvide(Touch("Song.kfn")));
    }

    [Fact]
    public async Task TheAssComesBeforeTheSsa()
    {
        var song = Touch("Song.mp4");
        Touch("Song.ssa", Script + "Dialogue: 0,0:00:01.00,0:00:05.00,Default,,0,0,0,,From ssa\n");
        Touch("Song.ass", Script + "Dialogue: 0,0:00:01.00,0:00:05.00,Default,,0,0,0,,From ass\n");

        Assert.Equal("From ass", Words((await _provider.GetTimedLyricsAsync(song))!));
    }

    // --- reading ---

    [Fact]
    public async Task TheWordsComeFromTheAss()
    {
        var song = Touch("Song.mp4");
        Touch("Song.ass", Script + Line);

        var lyrics = await _provider.GetTimedLyricsAsync(song);

        Assert.NotNull(lyrics);
        Assert.Equal("Hello world", Words(lyrics));
        Assert.Equal(640, lyrics.Bounds.Width);
    }

    [Fact]
    public async Task TheWordsComeFromTheSsa_WhenThatIsAllThereIs()
    {
        var song = Touch("Song.mp4");
        Touch("Song.ssa", Script + Line);

        Assert.Equal("Hello world", Words((await _provider.GetTimedLyricsAsync(song))!));
    }

    [Fact]
    public async Task NoSubtitleFile_GivesNull()
        => Assert.Null(await _provider.GetTimedLyricsAsync(Touch("Song.mp4")));

    [Fact]
    public async Task AnEmptyAss_GivesNull()
    {
        var song = Touch("Song.mp4");
        Touch("Song.ass");

        Assert.Null(await _provider.GetTimedLyricsAsync(song));
    }

    // A Comment line with no Effect is a line its author switched off.
    [Fact]
    public async Task AnAssWithOnlyCommentedOutLines_GivesNull()
    {
        var song = Touch("Song.mp4");
        Touch("Song.ass", Script + "Comment: 0,0:00:01.00,0:00:05.00,Default,,0,0,0,,{\\k100}Hello\n");

        Assert.Null(await _provider.GetTimedLyricsAsync(song));
    }

    // --- real-world shapes (Fixtures/README.md) ---

    private string Fixture(string name)
    {
        var song = Touch("Song.mp4");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", name), Path.Combine(_dir, "Song.ass"));
        return song;
    }

    private static List<string> AllWords(Abstractions.Models.TimedLyrics lyrics)
        => [.. lyrics.Pages.SelectMany(p => p.Lines).Select(l => string.Concat(l.Syllables.Select(s => s.Text)))];

    // Karaoke Mugen ships Aegisub templater output: every Dialogue is a generated fx line, and the
    // words are the karaoke Comment lines the templater commented out.
    [Fact]
    public async Task TemplaterOutput_ShowsTheKaraokeCommentLines_WithTheirOwnTimesAndStyles()
    {
        var lyrics = await _provider.GetTimedLyricsAsync(Fixture("templater-output.ass"));

        Assert.NotNull(lyrics);
        Assert.Equal(["La la la", "Oooh"], AllWords(lyrics));

        var first = lyrics.Pages[0];
        Assert.Equal(6.0, first.ShowFromSeconds, 6);
        Assert.Equal(8.5, first.ShowUntilSeconds, 6);
        Assert.Equal("Ann", first.Voice);
        Assert.Equal(new Abstractions.Models.LyricColor(0xFF, 0x8A, 0x00), first.Active);
        Assert.Equal([6.0, 6.5, 7.0], first.Lines[0].Syllables.Select(s => Math.Round(s.StartSeconds, 6)));

        Assert.Equal(new Abstractions.Models.LyricColor(0xFF, 0x57, 0x57), lyrics.Pages[1].Active);
    }

    // Karaoke Mugen's legend ("Main | Backing") names the singers' colours; it is not sung, so it
    // neither shows nor stands in for the words.
    [Fact]
    public async Task TemplaterOutputWithALegend_ShowsTheKaraokeCommentLines_AndNotTheLegend()
    {
        var lyrics = await _provider.GetTimedLyricsAsync(Fixture("templater-output-legend.ass"));

        Assert.NotNull(lyrics);
        Assert.Equal(["La la la", "Oooh"], AllWords(lyrics));
    }

    // Aegisub's furigana syntax: the templater draws the reading after the pipe small above the
    // word, so on a KHost screen only the word shows; a # syllable lengthens the one before it.
    [Fact]
    public async Task Furigana_ShowsTheWordWithoutItsReading()
    {
        var lyrics = await _provider.GetTimedLyricsAsync(Fixture("furigana.ass"));

        Assert.NotNull(lyrics);
        Assert.Equal(["今日は雨", "明た"], AllWords(lyrics));

        var line = lyrics.Pages[0].Lines[0].Syllables;
        Assert.Equal(["今日", "は", "雨"], line.Select(s => s.Text));
        Assert.Equal([1.0, 1.4, 1.7], line.Select(s => Math.Round(s.StartSeconds, 6)));
        Assert.Equal([1.4, 1.7, 2.2], line.Select(s => Math.Round(s.EndSeconds, 6)));
        Assert.Equal([4.0, 4.6], lyrics.Pages[1].Lines[0].Syllables.Select(s => Math.Round(s.StartSeconds, 6)));
    }

    [Fact]
    public async Task NotAnAssAtAll_GivesNull()
    {
        var song = Touch("Song.mp4");
        File.WriteAllBytes(Path.Combine(_dir, "Song.ass"), [0, 1, 2, 3, 0xFF, 0xFE, 0x80, 0x00, 0x7B, 0x5C]);

        Assert.Null(await _provider.GetTimedLyricsAsync(song));
    }

    [Fact]
    public async Task AnOversizedFile_GivesNull()
    {
        var song = Touch("Song.mp4");
        var path = Path.Combine(_dir, "Song.ass");
        File.WriteAllText(path, Script + Line);
        using (var stream = File.OpenWrite(path))
        {
            stream.SetLength(AssLyricsProvider.LargestFile + 1);
        }

        Assert.Null(await _provider.GetTimedLyricsAsync(song));
    }

    [Fact]
    public async Task AFileJustUnderTheLimit_IsRead()
    {
        var song = Touch("Song.mp4");
        var filler = string.Concat(Enumerable.Repeat("Comment: 0,0:00:01.00,0:00:02.00,Default,,0,0,0,fx,{\\k10}x\n", 20_000));
        Touch("Song.ass", Script + filler + Line);

        var lyrics = await _provider.GetTimedLyricsAsync(song);

        Assert.NotNull(lyrics);
        Assert.Single(lyrics.Pages);
    }

    [Fact]
    public async Task ATemplaterFile_ShowsTheSourceLineOnce()
    {
        var song = Touch("Song.mp4");
        var script = Script
            + "Comment: 0,0:00:01.00,0:00:05.00,Default,,0,0,0,karaoke,{\\k100}Hel{\\k100}lo\n"
            + "Dialogue: 0,0:00:01.00,0:00:05.00,Default,,0,0,0,karaoke,{\\k100}Hel{\\k100}lo\n"
            + string.Concat(Enumerable.Range(0, 50).Select(i => $"Dialogue: 2,0:00:01.00,0:00:02.00,Default,,0,0,0,fx,{{\\pos({i},9)\\p1}}m 0 0 l 4 4{{\\p0}}\n"));
        Touch("Song.ass", script);

        var lyrics = await _provider.GetTimedLyricsAsync(song);

        Assert.Single(lyrics!.Pages);
        Assert.Equal("Hello", Words(lyrics));
    }

    [Fact]
    public async Task ACancelledRead_Cancels()
    {
        var song = Touch("Song.mp4");
        Touch("Song.ass", Script + Line);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _provider.GetTimedLyricsAsync(song, cts.Token));
    }

    [Fact]
    public void TheHostsConstructor_TakesAContextItNeverReads()
        => Assert.NotNull(new AssLyricsProvider(null!, NullLogger<AssLyricsProvider>.Instance));

    // A file another program holds open is a song with no words this time, not a failed song.
    [Fact]
    public async Task AFileThatCannotBeRead_GivesNull_AndIsLoggedAsAWarning()
    {
        var song = Touch("Song.mp4");
        var ass = Touch("Song.ass", Script + Line);
        var logger = new ListLogger<AssLyricsProvider>();
        var provider = new AssLyricsProvider(null!, logger);

        using (new FileStream(ass, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Null(await provider.GetTimedLyricsAsync(song));
        }

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Contains(song, entry.Message);
        Assert.NotNull(entry.Exception);
    }

    [Fact]
    public async Task AReadableFile_LogsNothing()
    {
        var song = Touch("Song.mp4");
        Touch("Song.ass", Script + Line);
        var logger = new ListLogger<AssLyricsProvider>();

        Assert.NotNull(await new AssLyricsProvider(null!, logger).GetTimedLyricsAsync(song));
        Assert.Empty(logger.Entries);
    }

    // --- encodings ---

    [Fact]
    public async Task AUtf8FileWithAMark_IsRead()
    {
        var song = Touch("Song.mp4");
        File.WriteAllBytes(Path.Combine(_dir, "Song.ass"), [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(Script + Line.Replace("Hello", "Café"))]);

        Assert.Equal("Café world", Words((await _provider.GetTimedLyricsAsync(song))!));
    }

    [Fact]
    public async Task AUtf16File_IsRead()
    {
        var song = Touch("Song.mp4");
        File.WriteAllBytes(Path.Combine(_dir, "Song.ass"), [0xFF, 0xFE, .. Encoding.Unicode.GetBytes(Script + Line.Replace("Hello", "日本"))]);

        Assert.Equal("日本 world", Words((await _provider.GetTimedLyricsAsync(song))!));
    }

    [Fact]
    public async Task ALatin1File_IsRead()
    {
        var song = Touch("Song.mp4");
        File.WriteAllBytes(Path.Combine(_dir, "Song.ass"), Encoding.Latin1.GetBytes(Script + Line.Replace("Hello", "Café")));

        Assert.Equal("Café world", Words((await _provider.GetTimedLyricsAsync(song))!));
    }
}
