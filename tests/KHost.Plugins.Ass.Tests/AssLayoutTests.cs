using KHost.Abstractions.Models;

namespace KHost.Plugins.Ass.Tests;

public sealed class AssLayoutTests
{
    // 640x360 space; Default: size 40, bottom centre, margins 10/10/30. Top: size 30, top centre, marginV 15.
    private const string Header = """
        [Script Info]
        PlayResX: 640
        PlayResY: 360

        [V4+ Styles]
        Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, Alignment, MarginL, MarginR, MarginV
        Style: Default,Arial,40,&H0000FF00,&H000000FF,2,10,10,30
        Style: Top,Arial,30,&H00FFFFFF,&H00FF0000,8,20,20,15

        [Events]
        Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text

        """;

    private const double Line = 40 / 0.82;   // box height that makes the screen draw size 40

    private static TimedLyrics Lay(params string[] events)
        => AssLayout.Lay(AssParser.Parse(Header + string.Join("\n", events)))!;

    private static string D(string start, string end, string text, string style = "Default", string name = "")
        => $"Dialogue: 0,{start},{end},{style},{name},0,0,0,,{text}";

    private static LyricBox Box(TimedLyrics lyrics, int page = 0, int line = 0) => lyrics.Pages[page].Lines[line].Position!;

    [Fact]
    public void BoundsAreThePlayRes()
    {
        var lyrics = Lay(D("0:00:01.00", "0:00:05.00", "Hi"));

        Assert.Equal(new LyricBox(0, 0, 640, 360), lyrics.Bounds);
    }

    [Fact]
    public void NoEvents_IsNull()
    {
        Assert.Null(AssLayout.Lay(AssParser.Parse(Header)));
        Assert.Null(AssLayout.Lay(AssParser.Parse("")));
    }

    [Fact]
    public void APageIsUpFromTheDialogueStartToItsEnd()
    {
        var lyrics = Lay(D("0:00:10.00", "0:00:14.00", "{\\k100}Hi"));

        var page = Assert.Single(lyrics.Pages);
        Assert.Equal(10, page.ShowFromSeconds);
        Assert.Equal(14, page.ShowUntilSeconds);
    }

    [Fact]
    public void APage_StaysUpUntilItsLastSyllableEnds()
    {
        var lyrics = Lay(D("0:00:10.00", "0:00:11.00", "{\\k500}Hi"));

        Assert.Equal(15, lyrics.Pages[0].ShowUntilSeconds);
    }

    [Fact]
    public void PagesAreInTheOrderTheyAreShown_AndSeveralCanBeUpAtOnce()
    {
        var lyrics = Lay(
            D("0:00:20.00", "0:00:25.00", "Later"),
            D("0:00:10.00", "0:00:30.00", "Early"));

        Assert.Equal([10.0, 20.0], lyrics.Pages.Select(p => p.ShowFromSeconds));
    }

    [Fact]
    public void Duration_IsASecondPastTheLastPage()
    {
        var lyrics = Lay(D("0:00:10.00", "0:00:14.00", "Hi"));

        Assert.Equal(15, lyrics.DurationSeconds);
    }

    [Fact]
    public void SyllablesCarryTheirTimesAndText()
    {
        var lyrics = Lay(D("0:00:10.00", "0:00:14.00", "{\\k50}Hel{\\k50}lo {\\k100}you"));

        var syllables = lyrics.Pages[0].Lines[0].Syllables;
        Assert.Equal(["Hel", "lo ", "you"], syllables.Select(s => s.Text));
        Assert.Equal(new LyricSyllable(10, 10.5, "Hel"), syllables[0]);
        Assert.Equal(new LyricSyllable(11, 12, "you"), syllables[2]);
    }

    [Fact]
    public void PageColoursAndVoice_FollowTheStyleAndName()
    {
        var page = Lay(D("0:00:01.00", "0:00:05.00", "Hi", name: "Ann")).Pages[0];

        Assert.Equal(new LyricColor(0, 255, 0), page.Active);
        Assert.Equal(new LyricColor(255, 0, 0), page.Inactive);
        Assert.Equal("Ann", page.Voice);
    }

    // --- placement ---

    private static LyricAlignment Alignment(TimedLyrics lyrics, int page = 0, int line = 0) => lyrics.Pages[page].Lines[line].Alignment;

    // The screen places the words inside the box by the line's alignment, so the box is the room the
    // file gives the line (between the margins) and no guess at how wide the words will draw.
    [Fact]
    public void BottomCentre_SitsAboveTheMargin_SpanningTheMargins_Centred()
    {
        var lyrics = Lay(D("0:00:01.00", "0:00:05.00", "Hello"));
        var box = Box(lyrics);

        Assert.Equal(10, box.X, 6);
        Assert.Equal(620, box.Width, 6);
        Assert.Equal(360 - 30 - Line, box.Y, 6);
        Assert.Equal(Line, box.Height, 6);
        Assert.Equal(LyricAlignment.Center, Alignment(lyrics));
    }

    [Fact]
    public void ABoxDoesNotDependOnItsWords()
    {
        var lyrics = Lay(
            D("0:00:01.00", "0:00:05.00", "Hi"),
            D("0:00:06.00", "0:00:09.00", "A much, much longer line of words"));

        Assert.Equal(Box(lyrics, 0).X, Box(lyrics, 1).X, 6);
        Assert.Equal(Box(lyrics, 0).Width, Box(lyrics, 1).Width, 6);
    }

    [Fact]
    public void TheScreensFontSize_IsTheStylesSize()
    {
        var box = Box(Lay(D("0:00:01.00", "0:00:05.00", "Hello")));

        Assert.Equal(40, box.Height * 0.82, 6);
    }

    [Fact]
    public void TopCentre_SitsBelowTheTopMargin()
    {
        var box = Box(Lay(D("0:00:01.00", "0:00:05.00", "Hello", style: "Top")));

        Assert.Equal(15, box.Y, 6);
    }

    [Fact]
    public void LeftAlignment_StartsAtTheLeftMargin_RightEndsAtTheRightMargin()
    {
        var left = Lay(D("0:00:01.00", "0:00:05.00", "{\\an1}Hello"));
        var right = Lay(D("0:00:01.00", "0:00:05.00", "{\\an3}Hello"));

        Assert.Equal(new LyricBox(10, 360 - 30 - Line, 620, Line), Box(left));
        Assert.Equal(LyricAlignment.Start, Alignment(left));
        Assert.Equal(new LyricBox(10, 360 - 30 - Line, 620, Line), Box(right));
        Assert.Equal(LyricAlignment.End, Alignment(right));
    }

    [Theory]
    [InlineData("{\\an7}", LyricAlignment.Start)]
    [InlineData("{\\an4}", LyricAlignment.Start)]
    [InlineData("{\\an8}", LyricAlignment.Center)]
    [InlineData("{\\an5}", LyricAlignment.Center)]
    [InlineData("{\\an9}", LyricAlignment.End)]
    [InlineData("{\\an6}", LyricAlignment.End)]
    [InlineData("{\\a1}", LyricAlignment.Start)]
    [InlineData("{\\a7}", LyricAlignment.End)]
    [InlineData("{\\a10}", LyricAlignment.Center)]
    [InlineData("", LyricAlignment.Center)]
    public void EveryAlignmentTag_IsTheLinesAlignment(string tag, LyricAlignment expected)
        => Assert.Equal(expected, Alignment(Lay(D("0:00:01.00", "0:00:05.00", tag + "Hello"))));

    [Fact]
    public void TheStylesAlignment_IsTheLinesAlignment()
    {
        var lyrics = AssLayout.Lay(AssParser.Parse(Header.Replace("Style: Top,Arial,30,&H00FFFFFF,&H00FF0000,8,20,20,15", "Style: Top,Arial,30,&H00FFFFFF,&H00FF0000,9,20,20,15")
            + D("0:00:01.00", "0:00:05.00", "Hello", style: "Top")))!;

        Assert.Equal(LyricAlignment.End, Alignment(lyrics));
        Assert.Equal(new LyricBox(20, 15, 600, 30 / 0.82), Box(lyrics));
    }

    // Start and End are read in the song's direction: a line the file puts on the left starts at
    // the right in a right-to-left song, so it is that song's End.
    [Theory]
    [InlineData("{\\an1}", LyricAlignment.End)]
    [InlineData("{\\an2}", LyricAlignment.Center)]
    [InlineData("{\\an3}", LyricAlignment.Start)]
    public void ARightToLeftSong_MirrorsTheAlignment(string tag, LyricAlignment expected)
        => Assert.Equal(expected, Alignment(Lay(D("0:00:01.00", "0:00:05.00", tag + "שלום עולם"))));

    [Fact]
    public void MiddleAlignment_IsCentredVertically()
    {
        var box = Box(Lay(D("0:00:01.00", "0:00:05.00", "{\\an5}Hello")));

        Assert.Equal(180, box.Y + box.Height / 2, 6);
    }

    [Fact]
    public void Pos_AnchorsTheTextByItsAlignment()
    {
        var centre = Box(Lay(D("0:00:01.00", "0:00:05.00", "{\\an5\\pos(320,100)}Hello")));
        var bottomLeft = Box(Lay(D("0:00:01.00", "0:00:05.00", "{\\an1\\pos(50,200)}Hello")));
        var topRight = Box(Lay(D("0:00:01.00", "0:00:05.00", "{\\an9\\pos(600,40)}Hello")));

        Assert.Equal(320, centre.X + centre.Width / 2, 6);
        Assert.Equal(100, centre.Y + centre.Height / 2, 6);
        Assert.Equal(50, bottomLeft.X, 6);
        Assert.Equal(200, bottomLeft.Y + bottomLeft.Height, 6);
        Assert.Equal(600, topRight.X + topRight.Width, 6);
        Assert.Equal(40, topRight.Y, 6);
    }

    // A positioned line's box runs from its anchor as far as the frame lets it, keeping the anchor at
    // the edge (or the centre) the line is aligned to; the margins play no part, as in libass.
    [Fact]
    public void Pos_BoxRunsFromTheAnchorToTheFrame()
    {
        var left = Lay(D("0:00:01.00", "0:00:05.00", "{\\an1\\pos(50,200)}Hello"));
        var centre = Lay(D("0:00:01.00", "0:00:05.00", "{\\an5\\pos(100,100)}Hello"));
        var right = Lay(D("0:00:01.00", "0:00:05.00", "{\\an9\\pos(600,40)}Hello"));

        Assert.Equal((50.0, 590.0), (Box(left).X, Box(left).Width));
        Assert.Equal(LyricAlignment.Start, Alignment(left));
        Assert.Equal((0.0, 200.0), (Box(centre).X, Box(centre).Width));
        Assert.Equal(LyricAlignment.Center, Alignment(centre));
        Assert.Equal((0.0, 600.0), (Box(right).X, Box(right).Width));
        Assert.Equal(LyricAlignment.End, Alignment(right));
    }

    [Fact]
    public void Pos_OutsideTheFrame_IsHeldInsideIt()
    {
        var box = Box(Lay(D("0:00:01.00", "0:00:05.00", "{\\an3\\pos(-40,200)}Hello")));

        Assert.Equal(0, box.X, 6);
        Assert.True(box.Width > 0);
    }

    [Fact]
    public void ABreak_StacksLinesDownFromTheTop_AndUpFromTheBottomAnchor()
    {
        var bottom = Lay(D("0:00:01.00", "0:00:05.00", "One\\NTwo")).Pages[0];
        var top = Lay(D("0:00:01.00", "0:00:05.00", "One\\NTwo", style: "Top")).Pages[0];

        Assert.Equal(2, bottom.Lines.Count);
        Assert.Equal(360 - 30, bottom.Lines[1].Position!.Y + bottom.Lines[1].Position!.Height, 6);
        Assert.Equal(bottom.Lines[0].Position!.Y + bottom.Lines[0].Position!.Height, bottom.Lines[1].Position!.Y, 6);
        Assert.Equal(15, top.Lines[0].Position!.Y, 6);
        Assert.True(top.Lines[1].Position!.Y > top.Lines[0].Position!.Y);
    }

    [Fact]
    public void EachLineOfABlock_SharesTheBlocksRoomAndAlignment()
    {
        var page = Lay(D("0:00:01.00", "0:00:05.00", "{\\an3}Hi\\NA much longer line")).Pages[0];

        var a = page.Lines[0].Position!;
        var b = page.Lines[1].Position!;
        Assert.Equal((a.X, a.Width), (b.X, b.Width));
        Assert.All(page.Lines, l => Assert.Equal(LyricAlignment.End, l.Alignment));
    }

    [Fact]
    public void MarginsThatLeaveNoRoom_StillGiveABoxInsideTheFrame()
    {
        var box = Box(Lay("Dialogue: 0,0:00:01.00,0:00:05.00,Default,,400,400,0,,Hello"));

        Assert.True(box.Width > 0);
        Assert.InRange(box.X, 0, 640 - box.Width);
    }

    [Fact]
    public void ABoxNeverLeavesTheBounds()
    {
        var box = Box(Lay(D("0:00:01.00", "0:00:05.00", "{\\an1\\pos(630,500)}Hello World Again")));

        Assert.InRange(box.X, 0, 640 - box.Width);
        Assert.InRange(box.Y, 0, 360 - box.Height);
    }

    [Fact]
    public void TwoLinesUpAtOnceInOnePlace_AreKeptOffEachOther_TheLaterGoingUp()
    {
        var lyrics = Lay(
            D("0:00:01.00", "0:00:09.00", "First"),
            D("0:00:04.00", "0:00:12.00", "Second"));

        var first = Box(lyrics, 0);
        var second = Box(lyrics, 1);
        Assert.Equal(first.Y - Line, second.Y, 6);
    }

    [Fact]
    public void TwoTopLines_ArePushedDown()
    {
        var lyrics = Lay(
            D("0:00:01.00", "0:00:09.00", "First", style: "Top"),
            D("0:00:04.00", "0:00:12.00", "Second", style: "Top"));

        Assert.True(Box(lyrics, 1).Y > Box(lyrics, 0).Y + Box(lyrics, 0).Height - 0.01);
    }

    // How wide the words draw is the screen's to know, so two lines up together on one row are kept
    // apart whichever side each is aligned to.
    [Fact]
    public void TwoLinesUpTogether_OnOppositeSides_AreStillKeptOffEachOther()
    {
        var lyrics = Lay(
            D("0:00:01.00", "0:00:09.00", "{\\an1}Left"),
            D("0:00:01.00", "0:00:09.00", "{\\an3}Right"));

        Assert.Equal(Box(lyrics, 0).Y - Line, Box(lyrics, 1).Y, 6);
    }

    [Fact]
    public void LinesNotUpTogether_ShareTheirPlace()
    {
        var lyrics = Lay(
            D("0:00:01.00", "0:00:05.00", "First"),
            D("0:00:05.00", "0:00:09.00", "Second"));

        Assert.Equal(Box(lyrics, 0).Y, Box(lyrics, 1).Y, 6);
    }

    [Fact]
    public void ALineBeside_AnotherOfADifferentAlignmentRegion_IsNotMoved()
    {
        var lyrics = Lay(
            D("0:00:01.00", "0:00:09.00", "First"),
            D("0:00:01.00", "0:00:09.00", "Top one", style: "Top"));

        Assert.Equal(15, Box(lyrics, 1).Y, 6);
    }

    [Fact]
    public void PositionedLines_AreWhereTheySay_EvenOverEachOther()
    {
        var lyrics = Lay(
            D("0:00:01.00", "0:00:09.00", "{\\pos(320,300)}First"),
            D("0:00:01.00", "0:00:09.00", "{\\pos(320,300)}Second"));

        Assert.Equal(Box(lyrics, 0).Y, Box(lyrics, 1).Y, 6);
    }

    [Fact]
    public void ALineAlreadyThere_DoesNotPushAPositionedOne_AndPositionedLinesDoNotPushOthers()
    {
        var lyrics = Lay(
            D("0:00:01.00", "0:00:09.00", "{\\an2\\pos(320,330)}Fixed"),
            D("0:00:01.00", "0:00:09.00", "Free"));

        Assert.Equal(360 - 30 - Line, Box(lyrics, 1).Y, 6);
    }

    [Fact]
    public void ADuet_KeepsEachSingersLine()
    {
        var lyrics = Lay(
            D("0:00:01.00", "0:00:09.00", "Mine", name: "Ann"),
            D("0:00:01.00", "0:00:09.00", "Yours", name: "Bob"));

        Assert.Equal(["Ann", "Bob"], lyrics.Pages.Select(p => p.Voice));
    }

    [Fact]
    public void RightToLeftText_IsFlagged()
    {
        Assert.True(Lay(D("0:00:01.00", "0:00:05.00", "שלום עולם")).IsRightToLeft);
        Assert.True(Lay(D("0:00:01.00", "0:00:05.00", "مرحبا")).IsRightToLeft);
        Assert.False(Lay(D("0:00:01.00", "0:00:05.00", "Hello")).IsRightToLeft);
    }

    // --- count-ins ---

    [Fact]
    public void ALongOpening_GetsACountInThatEndsAtTheFirstWord()
    {
        var lyrics = Lay(D("0:00:20.00", "0:00:25.00", "{\\k100}Hi"));

        var bar = Assert.Single(lyrics.CountIns);
        Assert.Equal(17, bar.StartSeconds);
        Assert.Equal(20, bar.EndSeconds);
        Assert.Equal(3, bar.Steps);
        Assert.Equal(1, bar.StepSeconds);
        Assert.True(bar.Position.Y < Box(lyrics).Y);
        Assert.Equal(320, bar.Position.X + bar.Position.Width / 2, 6);
    }

    [Fact]
    public void ABriefOpening_GetsNone()
    {
        Assert.Empty(Lay(D("0:00:05.00", "0:00:09.00", "Hi")).CountIns);
    }

    [Fact]
    public void ALongBreakBetweenLines_GetsACountIn_AShortOneDoesNot()
    {
        var lyrics = Lay(
            D("0:00:02.00", "0:00:06.00", "{\\k200}One"),
            D("0:00:08.00", "0:00:11.00", "{\\k100}Two"),
            D("0:00:30.00", "0:00:33.00", "{\\k100}Three"));

        var bar = Assert.Single(lyrics.CountIns);
        Assert.Equal(27, bar.StartSeconds);
        Assert.Equal(30, bar.EndSeconds);
    }

    [Fact]
    public void AnOverlappingLine_DoesNotCountAsSilence()
    {
        var lyrics = Lay(
            D("0:00:00.50", "0:00:40.00", "{\\k4000}Long"),
            D("0:00:30.00", "0:00:35.00", "{\\k100}Inside"));

        Assert.Empty(lyrics.CountIns);
    }

    [Fact]
    public void ALayoutOfAnyParsedFile_HasSyllablesOnEveryLine()
    {
        var lyrics = Lay(D("0:00:01.00", "0:00:05.00", "a\\N\\N{\\k5}b\\N"));

        Assert.All(lyrics.Pages.SelectMany(p => p.Lines), line => Assert.NotEmpty(line.Syllables));
        Assert.Equal(2, lyrics.Pages[0].Lines.Count);
    }
}
