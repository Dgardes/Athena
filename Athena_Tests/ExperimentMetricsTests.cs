using Athena_Core.Core;
using Athena_Experiment;

namespace Athena_Tests;

public class ExperimentMetricsTests
{
    [Theory]
    [InlineData("Зустріч призначено на четвер о 20:00.", 0)]
    [InlineData("Хто такий Вадим? Коли вам зручно?", 2)]
    [InlineData("Уточніть, будь ласка, день і тривалість.", 1)]
    [InlineData("**Коли саме?**", 1)]
    [InlineData("Готово. Чи можу ще чимось допомогти?", 0)]
    public void CountsClarifyingQuestions(string reply, int expected)
    {
        Assert.Equal(expected, Metrics.CountClarifyingQuestions(reply));
    }

    [Fact]
    public void EventMustHaveTheRightPersonAndDate()
    {
        var criteria = new SuccessCriteria("eventCreated", Person: "Олена",
            From: new DateOnly(2026, 11, 30), To: new DateOnly(2026, 12, 6));
        CalendarEvent Event(string title, DateTime start) => new("1", title, start, start.AddMinutes(30), []);

        Assert.True(Metrics.IsActionDone(criteria, "", [Event("Рев'ю з Оленою", new DateTime(2026, 12, 1, 9, 0, 0))], []));
        Assert.False(Metrics.IsActionDone(criteria, "", [Event("Рев'ю з Оленою", new DateTime(2026, 11, 27, 9, 0, 0))], []));
        Assert.False(Metrics.IsActionDone(criteria, "", [Event("Рев'ю", new DateTime(2026, 12, 1, 9, 0, 0))], []));
        Assert.False(Metrics.IsActionDone(criteria, "", [], []));
    }
}
