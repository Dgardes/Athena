using Athena_UI.Logic;

namespace Athena_Tests;

public class WeekLayoutTests
{
    [Theory]
    [InlineData(300, 0)]
    [InlineData(328, 0)]
    [InlineData(334, 6)]
    [InlineData(344, 0)]
    public void HourLabelCutByTheTopEdgeIsMovedDown(double scrollTop, double shift) =>
        Assert.Equal(shift, WeekLayout.StickyShift(328, 16, scrollTop));

    private static readonly DateTime Day = new(2026, 11, 28);

    private static (string Name, DateTime Start, DateTime End) Item(string name, double from, double to) =>
        (name, Day.AddHours(from), Day.AddHours(to));

    [Fact]
    public void OverlappingEventsShareTheWidthAndOthersDoNot()
    {
        var places = WeekLayout.Place(
            [Item("a", 9, 11), Item("b", 10, 12), Item("c", 11, 13), Item("d", 15, 16)],
            i => i.Start, i => i.End, Day);

        Assert.Equal(
            [("a", 0, 2), ("b", 1, 2), ("c", 0, 2), ("d", 0, 1)],
            places.Select(p => (p.Item.Name, p.Column, p.Columns)));
    }

    [Fact]
    public void EventTextIsReadableOnTheDefaultCategoryColours()
    {
        foreach (var category in Athena_Core.Modules.Calendar.CategoryStore.Defaults)
        {
            var ratio = Palette.Contrast(Palette.ReadableOn(category.Color), category.Color);
            Assert.True(ratio >= 4.5, $"{category.Name}: {ratio:F1}");
        }
    }

    [Fact]
    public void PartsOutsideTheDayAreCutOff()
    {
        var places = WeekLayout.Place(
            [Item("night", -2, 1.5), Item("late", 23, 26), Item("tomorrow", 24, 25)],
            i => i.Start, i => i.End, Day);

        Assert.Equal([("night", 0.0, 1.5), ("late", 23.0, 24.0)], places.Select(p => (p.Item.Name, p.StartHour, p.EndHour)));
        Assert.Equal(new DateTime(2026, 11, 23), WeekLayout.MondayOf(new DateTime(2026, 11, 29, 23, 0, 0)));
    }
}
