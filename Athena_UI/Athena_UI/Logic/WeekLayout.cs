namespace Athena_UI.Logic;

/// <summary>Where a block goes inside a day column: the n-th of several side by side.</summary>
public sealed record BlockPlace<T>(T Item, double StartHour, double EndHour, int Column, int Columns);

public static class WeekLayout
{
    /// <summary>
    /// How far down to draw a label that the top edge of the view would cut in half, so that it
    /// stays readable while scrolling.
    /// </summary>
    public static double StickyShift(double labelTop, double labelHeight, double scrollTop) =>
        scrollTop > labelTop && scrollTop < labelTop + labelHeight ? scrollTop - labelTop : 0;

    /// <summary>Whether a block of this height has room for the title and the time on two lines.</summary>
    public static bool FitsTwoLines(double blockHeight) => blockHeight >= 36;

    /// <summary>The Monday of the week the day belongs to.</summary>
    public static DateTime MondayOf(DateTime day) => day.Date.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    /// <summary>
    /// Places the items of one day. Parts outside the day are cut off; items that overlap
    /// share the width, each group of overlapping items by itself.
    /// </summary>
    public static IReadOnlyList<BlockPlace<T>> Place<T>(
        IEnumerable<T> items, Func<T, DateTime> start, Func<T, DateTime> end, DateTime day)
    {
        var from = day.Date;
        var to = from.AddDays(1);
        var parts = items
            .Where(i => start(i) < to && end(i) > from)
            .Select(i => (Item: i,
                Start: ((start(i) < from ? from : start(i)) - from).TotalHours,
                End: ((end(i) > to ? to : end(i)) - from).TotalHours))
            .OrderBy(p => p.Start)
            .ThenByDescending(p => p.End)
            .ToList();

        var result = new List<BlockPlace<T>>();
        var group = new List<(T Item, double Start, double End, int Column)>();
        var columnEnds = new List<double>();
        var groupEnd = 0.0;

        void Close()
        {
            result.AddRange(group.Select(g => new BlockPlace<T>(g.Item, g.Start, g.End, g.Column, columnEnds.Count)));
            group.Clear();
            columnEnds.Clear();
        }

        foreach (var part in parts)
        {
            if (group.Count > 0 && part.Start >= groupEnd)
                Close();

            var column = columnEnds.FindIndex(e => e <= part.Start);
            if (column < 0)
            {
                column = columnEnds.Count;
                columnEnds.Add(part.End);
            }
            else
            {
                columnEnds[column] = part.End;
            }

            group.Add((part.Item, part.Start, part.End, column));
            groupEnd = group.Max(g => g.End);
        }

        Close();
        return result;
    }
}
