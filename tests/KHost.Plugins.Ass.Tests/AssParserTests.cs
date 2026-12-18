using KHost.Abstractions.Models;

namespace KHost.Plugins.Ass.Tests;

public sealed class AssParserTests
{
    private const string Header = """
        [Script Info]
        ScriptType: v4.00+
        PlayResX: 640
        PlayResY: 360

        [V4+ Styles]
        Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding
        Style: Default,Arial,40,&H0000FF00,&H000000FF,&H00000000,&H00000000,0,0,0,0,100,100,0,0,1,2,0,2,10,10,30,1
        Style: Top,Arial,30,&H00FFFFFF,&H00FF0000,&H00000000,&H00000000,0,0,0,0,100,100,0,0,1,2,0,8,20,20,15,1

        [Events]
        Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text

        """;

    private static AssDocument Parse(params string[] events)
        => AssParser.Parse(Header + string.Join("\n", events));

    private static AssEvent Only(params string[] events) => Assert.Single(Parse(events).Events);

    private static string Text(AssEvent e, int line = 0) => string.Concat(e.Lines[line].Select(s => s.Text));

    // --- script info ---

    [Fact]
    public void PlayRes_IsReadFromScriptInfo()
    {
        var doc = Parse();
        Assert.Equal(640, doc.PlayResX);
        Assert.Equal(360, doc.PlayResY);
    }

    [Fact]
    public void PlayRes_MissingIsTheSpecs384By288()
    {
        var doc = AssParser.Parse("[Events]\nFormat: Start, End, Text\nDialogue: 0:00:01.00,0:00:02.00,Hi");
        Assert.Equal(384, doc.PlayResX);
        Assert.Equal(288, doc.PlayResY);
    }

    [Theory]
    [InlineData("PlayResX: 1280", 1280, 960)]
    [InlineData("PlayResY: 720", 960, 720)]
    [InlineData("PlayResX: 0\nPlayResY: -5", 384, 288)]
    [InlineData("PlayResX: nope", 384, 288)]
    public void PlayRes_OneMissingOrBad_IsDerivedAtFourByThree(string info, double width, double height)
    {
        var doc = AssParser.Parse($"[Script Info]\n{info}\n[Events]\nFormat: Start, End, Text\nDialogue: 0:00:01.00,0:00:02.00,Hi");
        Assert.Equal(width, doc.PlayResX);
        Assert.Equal(height, doc.PlayResY);
    }

    // --- karaoke timing ---

    [Fact]
    public void KaraokeTags_AccumulateFromTheDialogueStart()
    {
        var e = Only("Dialogue: 0,0:00:10.00,0:00:14.00,Default,,0,0,0,,{\\k50}Hel{\\k25}lo {\\k100}world");

        var s = e.Lines[0];
        Assert.Equal(["Hel", "lo ", "world"], s.Select(x => x.Text));
        Assert.Equal([10.0, 10.5, 10.75], s.Select(x => x.StartSeconds));
        Assert.Equal([10.5, 10.75, 11.75], s.Select(x => x.EndSeconds));
    }

    [Theory]
    [InlineData("k")]
    [InlineData("K")]
    [InlineData("kf")]
    [InlineData("ko")]
    public void EveryKaraokeFlavour_IsTimedTheSame(string tag)
    {
        var e = Only($"Dialogue: 0,0:00:01.00,0:00:05.00,Default,,0,0,0,,{{\\{tag}100}}One{{\\{tag}50}}Two");

        Assert.Equal([1.0, 2.0], e.Lines[0].Select(x => x.StartSeconds));
        Assert.Equal([2.0, 2.5], e.Lines[0].Select(x => x.EndSeconds));
    }

    [Fact]
    public void KaraokeTimeTag_kt_IsNotATimingTag()
    {
        var e = Only("Dialogue: 0,0:00:01.00,0:00:05.00,Default,,0,0,0,,{\\kt50\\k100}One{\\k100}Two");

        Assert.Equal([1.0, 2.0], e.Lines[0].Select(x => x.StartSeconds));
    }

    [Fact]
    public void ATagsDuration_CanBeAFraction()
    {
        var e = Only("Dialogue: 0,0:00:00.00,0:00:05.00,Default,,0,0,0,,{\\k12.5}A{\\k10}B");

        Assert.Equal(0.125, e.Lines[0][0].EndSeconds, 6);
    }

    [Fact]
    public void TagsSharingABlock_AreAllRead()
    {
        var e = Only("Dialogue: 0,0:00:00.00,0:00:05.00,Default,,0,0,0,,{\\an8\\fs50\\k40\\b1\\3c&H00FF00&}Hi{\\k60}There");

        Assert.Equal(8, e.Alignment);
        Assert.Equal(50, e.FontSize);
        Assert.Equal([0.4, 1.0], e.Lines[0].Select(x => x.EndSeconds));
    }

    [Fact]
    public void ASilentKaraokeSpan_PushesTheNextSyllableLater()
    {
        var e = Only("Dialogue: 0,0:00:00.00,0:00:09.00,Default,,0,0,0,,{\\k100}One{\\k300}{\\k100}Two");

        Assert.Equal(["One", "Two"], e.Lines[0].Select(x => x.Text));
        Assert.Equal(4.0, e.Lines[0][1].StartSeconds);
    }

    [Fact]
    public void TextBeforeTheFirstTag_IsLitAtOnceAtTheStart()
    {
        var e = Only("Dialogue: 0,0:00:03.00,0:00:09.00,Default,,0,0,0,,Oh {\\k100}yes");

        Assert.Equal("Oh ", e.Lines[0][0].Text);
        Assert.Equal(3.0, e.Lines[0][0].StartSeconds);
        Assert.Equal(3.0, e.Lines[0][0].EndSeconds);
        Assert.Equal(3.0, e.Lines[0][1].StartSeconds);
    }

    [Fact]
    public void ASpaceOnItsOwn_JoinsTheNextSyllable_AndTheLineEndsAreTrimmed()
    {
        var e = Only("Dialogue: 0,0:00:00.00,0:00:09.00,Default,,0,0,0,,{\\k10} {\\k100}One{\\k20} {\\k100}Two{\\k10} ");

        Assert.Equal(["One", " Two"], e.Lines[0].Select(x => x.Text));
        Assert.Equal([0.1, 1.3], e.Lines[0].Select(x => x.StartSeconds).Select(x => Math.Round(x, 6)));
    }

    [Fact]
    public void ALineWithNoKaraokeTags_IsSweptOverItsDurationByWordLength()
    {
        var e = Only("Dialogue: 0,0:00:10.00,0:00:20.00,Default,,0,0,0,,aa bbbb cc");

        Assert.Equal(["aa", " bbbb", " cc"], e.Lines[0].Select(x => x.Text));
        Assert.Equal(10.0, e.Lines[0][0].StartSeconds);
        Assert.Equal(20.0, e.Lines[0][^1].EndSeconds, 6);
        Assert.Equal(12.5, e.Lines[0][0].EndSeconds, 6);      // 2 of 8 letters
        Assert.Equal(e.Lines[0][0].EndSeconds, e.Lines[0][1].StartSeconds, 6);
    }

    [Fact]
    public void AnEndAtOrBeforeTheStart_StillGivesAShownLine()
    {
        var e = Only("Dialogue: 0,0:00:10.00,0:00:10.00,Default,,0,0,0,,Hi there");

        Assert.Equal(10 + AssParser.MinimumEventSeconds, e.EndSeconds);
        Assert.True(e.Lines[0][^1].EndSeconds > 10);
    }

    // --- text handling ---

    [Fact]
    public void OverridesOtherThanKaraoke_AreStripped()
    {
        var e = Only("Dialogue: 0,0:00:00.00,0:00:05.00,Default,,0,0,0,,{\\blur2\\t(0,500,\\fs80\\k5)\\clip(0,0,10,10)\\fnArial}Hi {\\i1}there{\\i0}");

        Assert.Equal("Hi there", Text(e));
        Assert.Equal(40, e.FontSize);   // the \fs inside \t(...) does not count
    }

    [Fact]
    public void AKaraokeTagInsideATransform_IsNotATimingTag()
    {
        var e = Only("Dialogue: 0,0:00:00.00,0:00:05.00,Default,,0,0,0,,{\\t(0,100,\\k500)\\k100}One{\\k100}Two");

        Assert.Equal([0.0, 1.0], e.Lines[0].Select(x => x.StartSeconds));
    }

    [Fact]
    public void ABlockWithNoBackslash_IsAComment()
    {
        var e = Only("Dialogue: 0,0:00:00.00,0:00:05.00,Default,,0,0,0,,{TODO: check timing}Hello{another note} world");

        Assert.Equal("Hello world", Text(e));
    }

    [Fact]
    public void AnUnclosedBrace_IsJustText()
    {
        var e = Only("Dialogue: 0,0:00:00.00,0:00:05.00,Default,,0,0,0,,a { b");

        Assert.Equal("a { b", Text(e));
    }

    [Fact]
    public void HardBreakN_SplitsIntoLinesOnOnePage_TimingContinuesAcross()
    {
        var e = Only("Dialogue: 0,0:00:10.00,0:00:20.00,Default,,0,0,0,,{\\k100}First\\N{\\k100}Second");

        Assert.Equal(2, e.Lines.Count);
        Assert.Equal("First", Text(e, 0));
        Assert.Equal("Second", Text(e, 1));
        Assert.Equal(11.0, e.Lines[1][0].StartSeconds);
    }

    [Fact]
    public void ABreakInsideASyllable_SharesItsTimeByLength()
    {
        var e = Only("Dialogue: 0,0:00:00.00,0:00:20.00,Default,,0,0,0,,{\\k400}ab\\Ncd");

        Assert.Equal(2.0, e.Lines[0][0].EndSeconds, 6);
        Assert.Equal(2.0, e.Lines[1][0].StartSeconds, 6);
        Assert.Equal(4.0, e.Lines[1][0].EndSeconds, 6);
    }

    [Fact]
    public void SoftBreakn_IsASpace_UnlessWrapStyleIsTwo()
    {
        var text = "Dialogue: 0,0:00:00.00,0:00:05.00,Default,,0,0,0,,one\\ntwo";

        Assert.Equal("one two", Text(Only(text)));

        var wrap2 = AssParser.Parse(Header.Replace("[Script Info]", "[Script Info]\nWrapStyle: 2") + text);
        Assert.Equal(2, Assert.Single(wrap2.Events).Lines.Count);
    }

    [Fact]
    public void HardSpace_IsASpace()
    {
        Assert.Equal("a b", Text(Only("Dialogue: 0,0:00:00.00,0:00:05.00,Default,,0,0,0,,a\\hb")));
    }

    [Fact]
    public void CommasInTheText_AreKept()
    {
        Assert.Equal("Well, well, well", Text(Only("Dialogue: 0,0:00:00.00,0:00:05.00,Default,,0,0,0,,Well, well, well")));
    }

    private const string Template = "Comment: 0,0:00:00.00,0:00:00.00,Default,,0,0,0,template syl,{\\an5}";

    [Fact]
    public void Furigana_InATemplatedFile_KeepsTheWordAndDropsTheReading()
    {
        var doc = Parse(Template, "Dialogue: 0,0:00:00.00,0:00:05.00,Default,,0,0,0,,{\\k20}星|ほし {\\k30}の{\\k40}空｜!そら");

        Assert.Equal(["星 ", "の", "空"], Assert.Single(doc.Events).Lines[0].Select(s => s.Text));
    }

    [Theory]
    [InlineData("#")]
    [InlineData("＃")]
    [InlineData("#|し")]
    [InlineData("#tag")]
    public void AHashSyllable_InATemplatedFile_LengthensTheOneBefore(string hash)
    {
        var doc = Parse(Template, $"Dialogue: 0,0:00:00.00,0:00:05.00,Default,,0,0,0,,{{\\k20}}明日{{\\k30}}{hash}{{\\k40}}ま");

        var line = Assert.Single(doc.Events).Lines[0];
        Assert.Equal(["明日", "ま"], line.Select(s => s.Text));
        Assert.Equal(0.5, line[0].EndSeconds, 6);
        Assert.Equal(0.5, line[1].StartSeconds, 6);
    }

    [Fact]
    public void FuriganaBesideABreak_KeepsTheNextLine()
    {
        var doc = Parse(Template, "Dialogue: 0,0:00:00.00,0:00:05.00,Default,,0,0,0,,{\\k20}星|ほし\\Nnext");

        Assert.Equal(["星", "next"], Assert.Single(doc.Events).Lines.Select(l => string.Concat(l.Select(s => s.Text))));
    }

    // Without the templater no renderer reads the syntax: libass draws the pipe, and so does KHost.
    [Fact]
    public void PipesAndHashes_InAFileWithNoTemplates_AreText()
    {
        var e = Only("Dialogue: 0,0:00:00.00,0:00:05.00,Default,,0,0,0,,{\\k20}Rock | {\\k20}#1");

        Assert.Equal("Rock | #1", Text(e));
    }

    [Fact]
    public void ADrawing_IsNotText()
    {
        var doc = Parse(
            "Dialogue: 0,0:00:00.00,0:00:05.00,Default,,0,0,0,,{\\p1}m 0 0 l 10 0 10 10 0 10{\\p0}",
            "Dialogue: 0,0:00:00.00,0:00:05.00,Default,,0,0,0,,{\\p1}m 0 0 l 5 5{\\p0}Real");

        Assert.Equal("Real", Text(Assert.Single(doc.Events)));
    }

    [Fact]
    public void ALineWithNoWords_IsDropped()
    {
        Assert.Empty(Parse("Dialogue: 0,0:00:00.00,0:00:05.00,Default,,0,0,0,,{\\k50}  {\\k10}").Events);
    }

    // --- which lines count ---

    [Fact]
    public void KaraokeCommentLines_AreIgnored_WhenThereAreDialogueLyrics()
    {
        var doc = Parse(
            "Comment: 0,0:00:00.00,0:00:05.00,Default,,0,0,0,karaoke,{\\k50}Source",
            "Dialogue: 0,0:00:00.00,0:00:05.00,Default,,0,0,0,,{\\k50}Shown");

        Assert.Equal("Shown", Text(Assert.Single(doc.Events)));
    }

    // Aegisub's templater comments out each line it applies templates to and marks it "karaoke";
    // what it generates is all Effect "fx". With nothing else to show, the source lines are the words.
    [Fact]
    public void KaraokeCommentLines_AreTheWords_WhenEveryDialogueIsTemplaterOutput()
    {
        var doc = Parse(
            "Comment: 0,0:00:00.00,0:00:00.00,Default,,0,0,0,template pre-line all keeptags,{\\fad(300,200)}",
            "Comment: 0,0:00:02.00,0:00:05.00,Top,Ann,0,0,0,karaoke,{\\k50}Sour{\\k50}ce",
            "Comment: 0,0:00:06.00,0:00:08.00,Default,,0,0,0,Karaoke,{\\k50}Two",
            "Dialogue: 0,0:00:01.10,0:00:05.20,Top,Ann,0,0,0,fx,{\\k90\\fad(300,200)}{\\k50}Sour{\\k50}ce");

        Assert.Equal(2, doc.Events.Count);
        var e = doc.Events[0];
        Assert.Equal("Source", Text(e));
        Assert.Equal(2.0, e.StartSeconds);
        Assert.Equal(5.0, e.EndSeconds);
        Assert.Equal(8, e.Alignment);          // the Top style's
        Assert.Equal("Ann", e.Voice);
        Assert.Equal([2.0, 2.5], e.Lines[0].Select(s => s.StartSeconds));
    }

    [Theory]
    [InlineData("")]
    [InlineData("template pre-line all keeptags")]
    [InlineData("template syl")]
    [InlineData("code once")]
    [InlineData("code line")]
    [InlineData("mixin syl")]
    [InlineData("fx")]
    public void OtherCommentLines_AreNeverWords(string effect)
    {
        Assert.Empty(Parse($"Comment: 0,0:00:00.00,0:00:05.00,Default,,0,0,0,{effect},{{\\k50}}Hi").Events);
    }

    [Theory]
    [InlineData("fx")]
    [InlineData("FX")]
    [InlineData("template line")]
    [InlineData("template syl all")]
    [InlineData("code once")]
    [InlineData("mixin syl")]
    [InlineData("fx;something")]
    public void TemplaterLines_AreIgnored(string effect)
    {
        Assert.Empty(Parse($"Dialogue: 0,0:00:00.00,0:00:05.00,Default,,0,0,0,{effect},{{\\k50}}Hi").Events);
    }

    [Theory]
    [InlineData("legend")]
    [InlineData("Legend")]
    public void KaraokeMugenLegendLines_AreNotWords(string effect)
    {
        var doc = Parse(
            $"Dialogue: 0,0:00:00.00,0:00:10.00,Default,,0,0,0,{effect},{{\\k1000}}{{\\k0}}Main | Backing",
            "Dialogue: 0,0:00:02.00,0:00:05.00,Default,,0,0,0,,{\\k50}Sung");

        Assert.Equal("Sung", Text(Assert.Single(doc.Events)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("karaoke")]
    [InlineData("Karaoke")]
    public void PlainAndKaraokeEffects_AreKept(string effect)
    {
        Assert.Single(Parse($"Dialogue: 0,0:00:00.00,0:00:05.00,Default,,0,0,0,{effect},{{\\k50}}Hi").Events);
    }

    [Fact]
    public void LayeredCopiesOfOneLine_AreDrawnOnce()
    {
        var doc = Parse(
            "Dialogue: 0,0:00:01.00,0:00:05.00,Default,,0,0,0,,{\\k50}Hi",
            "Dialogue: 1,0:00:01.00,0:00:05.00,Default,,0,0,0,,{\\k50}Hi",
            "Dialogue: 0,0:00:06.00,0:00:09.00,Default,,0,0,0,,{\\k50}Hi");

        Assert.Equal(2, doc.Events.Count);
    }

    [Fact]
    public void ASingerOfTheSameWords_IsNotADuplicate()
    {
        var doc = Parse(
            "Dialogue: 0,0:00:01.00,0:00:05.00,Default,Ann,0,0,0,,Hi",
            "Dialogue: 0,0:00:01.00,0:00:05.00,Default,Bob,0,0,0,,Hi");

        Assert.Equal(2, doc.Events.Count);
    }

    [Fact]
    public void Voice_IsTheNameField()
    {
        Assert.Equal("Alice", Only("Dialogue: 0,0:00:00.00,0:00:05.00,Default, Alice ,0,0,0,,Hi").Voice);
        Assert.Null(Only("Dialogue: 0,0:00:00.00,0:00:05.00,Default,,0,0,0,,Hi").Voice);
    }

    [Fact]
    public void Voice_ReadsAnActorColumnToo()
    {
        var doc = AssParser.Parse("[Events]\nFormat: Start, End, Actor, Text\nDialogue: 0:00:01.00,0:00:02.00,Bob,Hi");

        Assert.Equal("Bob", Assert.Single(doc.Events).Voice);
    }

    // --- styles ---

    [Fact]
    public void StyleColoursAndSize_ComeFromTheLinesStyle()
    {
        var e = Only("Dialogue: 0,0:00:00.00,0:00:05.00,Default,,0,0,0,,Hi");

        Assert.Equal(new LyricColor(0, 255, 0), e.Active);      // Primary &H0000FF00 is green: the sung colour
        Assert.Equal(new LyricColor(255, 0, 0), e.Inactive);    // Secondary &H000000FF is red: not yet sung
        Assert.Equal(40, e.FontSize);
        Assert.Equal(2, e.Alignment);
        Assert.Equal(30, e.MarginV);
    }

    [Fact]
    public void StyleNames_MatchInAnyCase_AndFallBackToDefault()
    {
        Assert.Equal(8, Only("Dialogue: 0,0:00:00.00,0:00:05.00,TOP,,0,0,0,,Hi").Alignment);
        Assert.Equal(2, Only("Dialogue: 0,0:00:00.00,0:00:05.00,Missing,,0,0,0,,Hi").Alignment);
    }

    [Fact]
    public void AMissingStyleWithNoDefault_HasNoColours()
    {
        var doc = AssParser.Parse("[Events]\nFormat: Start, End, Style, Text\nDialogue: 0:00:01.00,0:00:02.00,Nope,Hi");
        var e = Assert.Single(doc.Events);

        Assert.Null(e.Active);
        Assert.Null(e.Inactive);
    }

    [Fact]
    public void EventMargins_ReplaceTheStylesOnlyWhenNotZero()
    {
        var e = Only("Dialogue: 0,0:00:00.00,0:00:05.00,Default,,0,50,0,,Hi");

        Assert.Equal(10, e.MarginL);
        Assert.Equal(50, e.MarginR);
        Assert.Equal(30, e.MarginV);
    }

    [Fact]
    public void OverrideTags_SetPositionAlignmentSizeAndColours()
    {
        var e = Only("Dialogue: 0,0:00:00.00,0:00:05.00,Default,,0,0,0,,{\\an7\\pos(100.5,200)\\fs64\\1c&H0000FF&\\2c&HFF0000&}Hi");

        Assert.Equal(7, e.Alignment);
        Assert.Equal(100.5, e.PosX);
        Assert.Equal(200, e.PosY);
        Assert.Equal(64, e.FontSize);
        Assert.Equal(new LyricColor(255, 0, 0), e.Active);
        Assert.Equal(new LyricColor(0, 0, 255), e.Inactive);
    }

    [Fact]
    public void ASizeOrColourAfterTheFirstLetter_IsIgnored()
    {
        var e = Only("Dialogue: 0,0:00:00.00,0:00:05.00,Default,,0,0,0,,A{\\fs99\\1c&H0000FF&}B");

        Assert.Equal(40, e.FontSize);
        Assert.Equal(new LyricColor(0, 255, 0), e.Active);
    }

    [Fact]
    public void Move_UsesWhereItStarts()
    {
        var e = Only("Dialogue: 0,0:00:00.00,0:00:05.00,Default,,0,0,0,,{\\move(10,20,300,400)}Hi");

        Assert.Equal(10, e.PosX);
        Assert.Equal(20, e.PosY);
    }

    [Fact]
    public void LegacyAlignmentTag_IsConverted()
    {
        Assert.Equal(7, Only("Dialogue: 0,0:00:00.00,0:00:05.00,Default,,0,0,0,,{\\a5}Hi").Alignment);
        Assert.Equal(5, Only("Dialogue: 0,0:00:00.00,0:00:05.00,Default,,0,0,0,,{\\a10}Hi").Alignment);
        Assert.Equal(3, Only("Dialogue: 0,0:00:00.00,0:00:05.00,Default,,0,0,0,,{\\a3}Hi").Alignment);
    }

    [Fact]
    public void FirstAlignmentAndPosition_Win()
    {
        var e = Only("Dialogue: 0,0:00:00.00,0:00:05.00,Default,,0,0,0,,{\\an8\\pos(1,2)}A{\\an1\\pos(9,9)}B");

        Assert.Equal(8, e.Alignment);
        Assert.Equal(1, e.PosX);
    }

    // --- SSA ---

    private const string Ssa = """
        [Script Info]
        ScriptType: v4.00

        [V4 Styles]
        Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, TertiaryColour, BackColour, Bold, Italic, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, AlphaLevel, Encoding
        Style: *Default,Arial,24,16711680,255,0,0,0,0,1,2,0,6,12,14,16,0,0
        Style: Low,Arial,24,65280,255,0,0,0,0,1,2,0,2,12,14,16,0,0

        [Events]
        Format: Marked, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
        Dialogue: Marked=0,0:00:01.00,0:00:04.00,Default,Ann,0000,0000,0000,,{\k50}Sa{\k50}ng
        Dialogue: Marked=0,0:00:05.00,0:00:06.00,Low,,0000,0000,0000,,Hi
        """;

    [Fact]
    public void Ssa_ReadsLegacyColoursAndAlignment()
    {
        var doc = AssParser.Parse(Ssa);

        Assert.Equal(2, doc.Events.Count);
        var e = doc.Events[0];
        Assert.Equal(new LyricColor(0, 0, 255), e.Active);      // decimal 16711680 = 0xFF0000 = blue (BGR)
        Assert.Equal(new LyricColor(255, 0, 0), e.Inactive);
        Assert.Equal(8, e.Alignment);                           // SSA 6 = top centre
        Assert.Equal("Ann", e.Voice);
        Assert.Equal(["Sa", "ng"], e.Lines[0].Select(s => s.Text));
        Assert.Equal(2, doc.Events[1].Alignment);
    }

    [Fact]
    public void Ssa_AlignmentMapping()
    {
        Assert.Equal(1, AssParser.FromLegacyAlignment(1));
        Assert.Equal(7, AssParser.FromLegacyAlignment(5));
        Assert.Equal(9, AssParser.FromLegacyAlignment(7));
        Assert.Equal(4, AssParser.FromLegacyAlignment(9));
        Assert.Equal(6, AssParser.FromLegacyAlignment(11));
        Assert.Null(AssParser.FromLegacyAlignment(4));
        Assert.Null(AssParser.FromLegacyAlignment(12));
        Assert.Null(AssParser.FromLegacyAlignment(0));
    }

    // --- formats and tolerance ---

    [Fact]
    public void ColumnOrder_FollowsTheFormatLine()
    {
        var doc = AssParser.Parse("[Events]\nFormat: Text, End, Start\nDialogue: Hello,0:00:09.00,0:00:05.00");

        var e = Assert.Single(doc.Events);
        // Text is not last here, so only columns before it are split; it is read as the first field.
        Assert.Equal(5.0, e.StartSeconds);
        Assert.Equal(9.0, e.EndSeconds);
    }

    [Fact]
    public void NoFormatLines_UseTheStandardColumnOrder()
    {
        var doc = AssParser.Parse("[Events]\nDialogue: 0,0:00:01.00,0:00:03.00,Default,Bob,0,0,0,,{\\k100}Hi");

        var e = Assert.Single(doc.Events);
        Assert.Equal("Bob", e.Voice);
        Assert.Equal("Hi", Text(e));
    }

    [Theory]
    [InlineData("0:00:01.50", 1.5)]
    [InlineData("0:00:01.5", 1.5)]
    [InlineData("0:00:01.05", 1.05)]
    [InlineData("0:00:01.123", 1.123)]
    [InlineData("0:00:01", 1)]
    [InlineData("1:02:03.04", 3723.04)]
    [InlineData("  0:01:00.00  ", 60)]
    public void Times_Parse(string text, double seconds)
    {
        Assert.True(AssParser.TryTime(text, out var parsed));
        Assert.Equal(seconds, parsed, 6);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1.5")]
    [InlineData("0:00")]
    [InlineData("0:00:01.")]
    [InlineData("-0:00:01.00")]
    public void BadTimes_AreRefused(string text) => Assert.False(AssParser.TryTime(text, out _));

    [Theory]
    [InlineData("&H00FF8040", 0x40, 0x80, 0xFF)]
    [InlineData("&HFF8040&", 0x40, 0x80, 0xFF)]
    [InlineData("&H00FF8040&", 0x40, 0x80, 0xFF)]
    [InlineData("&HFF&", 0xFF, 0, 0)]
    [InlineData("&h0000ff00", 0, 0xFF, 0)]
    [InlineData("16711680", 0, 0, 0xFF)]
    [InlineData("-1", 255, 255, 255)]
    public void Colours_Parse(string text, int r, int g, int b)
        => Assert.Equal(new LyricColor((byte)r, (byte)g, (byte)b), AssParser.ParseColor(text));

    [Theory]
    [InlineData("")]
    [InlineData("&H")]
    [InlineData("&HZZ&")]
    [InlineData("red")]
    [InlineData("&H123456789")]
    public void BadColours_AreNull(string text) => Assert.Null(AssParser.ParseColor(text));

    [Fact]
    public void FontsAndGraphicsSections_AreIgnored()
    {
        var doc = AssParser.Parse(Header + "Dialogue: 0,0:00:01.00,0:00:02.00,Default,,0,0,0,,Hi\n[Fonts]\nfontname: a.ttf\nDialogue: 0,0:00:01.00,0:00:02.00,Default,,0,0,0,,Not me\n[Aegisub Project Garbage]\nLast Style Storage: Default");

        Assert.Single(doc.Events);
    }

    [Fact]
    public void AnOutOfOrderFile_StillReadsStylesDeclaredAfterTheEventsHeader()
    {
        var doc = AssParser.Parse("[Events]\nFormat: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\nDialogue: 0,0:00:01.00,0:00:02.00,Big,,0,0,0,,Hi\n[V4+ Styles]\nFormat: Name, Fontsize, Alignment\nStyle: Big,77,5");

        var e = Assert.Single(doc.Events);
        Assert.Equal(77, e.FontSize);
        Assert.Equal(5, e.Alignment);
    }

    [Fact]
    public void WindowsLineEndings_AndABomCharacter_AreFine()
    {
        var doc = AssParser.Parse("\uFEFF" + (Header + "Dialogue: 0,0:00:01.00,0:00:02.00,Default,,0,0,0,,Hi").Replace("\n", "\r\n"));

        Assert.Equal("Hi", Text(Assert.Single(doc.Events)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("garbage")]
    [InlineData("[Events]")]
    [InlineData("[Events]\nDialogue:")]
    [InlineData("[Events]\nDialogue: ,,,,")]
    [InlineData("[Events]\nFormat: Start, End, Text\nDialogue: x,y,z")]
    [InlineData("[Events]\nFormat:\nDialogue: 0:00:01.00,0:00:02.00,Hi")]
    [InlineData("[Events]\nFormat: Start, End\nDialogue: 0:00:01.00,0:00:02.00")]
    [InlineData("[Events]\nFormat: Start, End, Text\nDialogue: 0:00:01.00")]
    [InlineData("[V4+ Styles]\nFormat: Name\nStyle:\nStyle: ,,,\n[Events]\nFormat: Start, End, Style, Text\nDialogue: 0:00:01.00,0:00:02.00,,{\\pos(")]
    [InlineData("[Events]\nFormat: Start, End, Text\nDialogue: 0:00:01.00,0:00:02.00,{\\k99999999999999999999}x{\\pos(1e999,NaN)}y{\\fs}{\\an}{\\1c&}{\\p}z")]
    [InlineData("[Events]\nFormat: Start, End, Text\nDialogue: 9999:99:99.999,0:00:02.00,x")]
    [InlineData("[Script Info]\nPlayResX: 1e999\nPlayResY: NaN\nWrapStyle: -3")]
    public void Malformed_NeverThrows(string text)
    {
        var doc = AssParser.Parse(text);
        Assert.NotNull(doc);
    }

    [Fact]
    public void RandomGarbage_NeverThrows()
    {
        var random = new Random(1234);
        const string alphabet = "{}\\()&,:;.[]kKfoNnhpt0123456789 \nDialogueFormat:Events";

        for (var i = 0; i < 400; i++)
        {
            var chars = Enumerable.Range(0, random.Next(0, 400)).Select(_ => alphabet[random.Next(alphabet.Length)]).ToArray();
            var body = "[Events]\nFormat: Start, End, Text\nDialogue: 0:00:01.00,0:00:05.00," + new string(chars);

            var doc = AssParser.Parse(new string(chars));
            Assert.NotNull(doc);

            var shaped = AssParser.Parse(body);
            _ = AssLayout.Lay(shaped);   // must not throw either, whatever it is given
            Assert.NotNull(shaped);
        }
    }

    [Fact]
    public void ANullText_IsRefused()
        => Assert.Throws<ArgumentNullException>(() => AssParser.Parse(null!));
}
