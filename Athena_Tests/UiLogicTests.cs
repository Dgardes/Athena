using Athena_UI.Logic;

namespace Athena_Tests;

public class UiLogicTests
{
    [Theory]
    [InlineData("1800", "18:00")]
    [InlineData("18.00", "18:00")]
    [InlineData("18 00", "18:00")]
    [InlineData("18", "18:00")]
    [InlineData(" 9:05 ", "09:05")]
    [InlineData("930", "09:30")]
    [InlineData("0", "00:00")]
    public void TimeIsReadHoweverItIsTyped(string typed, string expected) =>
        Assert.Equal(expected, TimeInput.Format(TimeInput.Parse(typed)!.Value));

    [Theory]
    [InlineData("")]
    [InlineData("25")]
    [InlineData("18:60")]
    [InlineData("18:5")]
    [InlineData("12345")]
    [InlineData("вечір")]
    [InlineData("1:2:3")]
    public void TextThatIsNoTimeIsRefused(string typed) => Assert.Null(TimeInput.Parse(typed));

    [Theory]
    [InlineData(0, 1)]
    [InlineData(247, 1)]
    [InlineData(511, 1)]
    [InlineData(512, 2)]
    [InlineData(1300, 4)]
    public void CardsGetAsManyColumnsAsFit(double width, int columns) =>
        Assert.Equal(columns, CardGrid.Columns(width, 248, 16));

    [Fact]
    public void OnlyTallBlocksShowTheTimeOnItsOwnLine()
    {
        Assert.False(WeekLayout.FitsTwoLines(0.5 * 48 - 2));
        Assert.True(WeekLayout.FitsTwoLines(48 - 2));
    }

    [Fact]
    public void BackAndForwardWalkTheVisitedPlaces()
    {
        var history = new NavigationHistory<string>("chat");
        history.Go("calendar");
        history.Go("people");
        Assert.False(history.Go("people"));

        Assert.True(history.Back());
        Assert.Equal("calendar", history.Current);
        Assert.True(history.Forward());
        Assert.Equal("people", history.Current);
        Assert.False(history.CanGoForward);

        history.Back();
        history.Go("settings");
        Assert.False(history.Forward());
        Assert.True(history.Back());
        Assert.Equal("calendar", history.Current);
    }

    [Fact]
    public void TextIsReadableInBothThemes()
    {
        foreach (var p in new[] { Palette.Dark, Palette.Light })
        {
            foreach (var surface in new[] { p.Background, p.Panel, p.Raised })
            {
                Assert.True(Palette.Contrast(p.Text, surface) >= 4.5, $"text on {surface}");
                Assert.True(Palette.Contrast(p.Muted, surface) >= 4.5, $"muted on {surface}");
                Assert.True(Palette.Contrast(p.Danger, surface) >= 4.5, $"danger on {surface}");
            }

            Assert.True(Palette.Contrast(p.OnAccent, p.Accent) >= 4.5, "text on accent");
        }
    }
}
