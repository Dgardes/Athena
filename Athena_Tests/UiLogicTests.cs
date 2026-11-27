using Athena_UI.Logic;

namespace Athena_Tests;

public class UiLogicTests
{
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
