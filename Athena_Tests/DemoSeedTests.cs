using Athena_Core.Composition;
using Athena_Core.Core;
using Athena_Core.Modules;
using Athena_Core.Modules.People;
using Athena_Core.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Athena_Tests;

public class DemoSeedTests
{
    // Monday, Wednesday, Friday, Saturday, Sunday.
    public static TheoryData<string> Days => ["2026-11-30", "2026-12-02", "2026-12-04", "2026-12-05", "2026-12-06"];

    private static List<DemoEvent> On(IEnumerable<DemoEvent> events, DateOnly day) =>
        events.Where(e => DateOnly.FromDateTime(e.Start) == day).ToList();

    [Theory]
    [MemberData(nameof(Days))]
    public void ScheduleCoversTwoWeeksFromMonday(string text)
    {
        var x = DateOnly.Parse(text);
        var schedule = DemoSeedData.Schedule(x);
        var first = DemoSeedData.FirstDay(x);

        Assert.Equal(DayOfWeek.Monday, first.DayOfWeek);
        Assert.InRange(x.DayNumber - first.DayNumber, 0, 6);
        Assert.All(schedule, e => Assert.InRange(DateOnly.FromDateTime(e.Start), first, first.AddDays(13)));
        Assert.Equal(10, schedule.Count(e => e.Title == DemoSeedData.Study));
        Assert.All(schedule.Where(e => e.Title == DemoSeedData.Study),
            e => Assert.True(e.Start.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)));
    }

    [Theory]
    [MemberData(nameof(Days))]
    public void WorkFollowsTwoOnTwoOffFromDayX(string text)
    {
        var x = DateOnly.Parse(text);
        var schedule = DemoSeedData.Schedule(x);
        var first = DemoSeedData.FirstDay(x);

        for (var day = first; day < first.AddDays(14); day = day.AddDays(1))
        {
            var expected = ((day.DayNumber - x.DayNumber) % 4 + 4) % 4 is 1 or 2;
            var work = On(schedule, day).Where(e => e.Title == DemoSeedData.Work).ToList();
            Assert.Equal(expected ? 1 : 0, work.Count);
            if (expected)
                Assert.Equal((new TimeSpan(17, 0, 0), new TimeSpan(21, 0, 0)), (work[0].Start.TimeOfDay, work[0].End.TimeOfDay));
        }

        Assert.False(DemoSeedData.IsWorkDay(x.AddDays(-1), x));
        Assert.False(DemoSeedData.IsWorkDay(x, x));
        Assert.True(DemoSeedData.IsWorkDay(x.AddDays(1), x));
        Assert.True(DemoSeedData.IsWorkDay(x.AddDays(2), x));
        Assert.False(DemoSeedData.IsWorkDay(x.AddDays(3), x));
        Assert.False(DemoSeedData.IsWorkDay(x.AddDays(4), x));
    }

    [Theory]
    [MemberData(nameof(Days))]
    public void GymOnlyOnDayXAndEveningOfXPlus3IsFree(string text)
    {
        var x = DateOnly.Parse(text);
        var schedule = DemoSeedData.Schedule(x);

        var gym = Assert.Single(schedule, e => e.Title == DemoSeedData.Gym);
        Assert.Equal(x.ToDateTime(new TimeOnly(17, 0)), gym.Start);
        Assert.Equal(x.ToDateTime(new TimeOnly(19, 0)), gym.End);

        // After the gym nothing else is planned on day X, so 19:00 is the first slot after 18:00.
        Assert.DoesNotContain(On(schedule, x), e => e.End > gym.End);

        // X+1 and X+2 are busy in the evening, X+3 is the next free evening.
        Assert.Contains(On(schedule, x.AddDays(1)), e => e.Title == DemoSeedData.Work);
        Assert.Contains(On(schedule, x.AddDays(2)), e => e.Title == DemoSeedData.Work);
        Assert.DoesNotContain(On(schedule, x.AddDays(3)), e => e.End.TimeOfDay > new TimeSpan(14, 0, 0));
    }

    [Theory]
    [MemberData(nameof(Days))]
    public void EventsDoNotOverlap(string text)
    {
        var schedule = DemoSeedData.Schedule(DateOnly.Parse(text));

        for (var i = 1; i < schedule.Count; i++)
            Assert.True(schedule[i - 1].End <= schedule[i].Start, $"{schedule[i - 1].Title} / {schedule[i].Title}");
    }

    /// <summary>Section 4 with a scripted model: both moves wait for one "yes".</summary>
    [Fact]
    public async Task DemoScenarioAsksOnceForBothMoves()
    {
        var x = new DateOnly(2026, 12, 2);
        var llm = new FakeLlmProvider();
        var services = new ServiceCollection()
            .AddSingleton<TimeProvider>(new ReferenceClock(x.ToDateTime(new TimeOnly(15, 0))))
            .AddSingleton<ILLMProvider>(llm)
            .AddSingleton<INotificationService>(new RecordingNotifications())
            .AddAthena(SqliteStorageProvider.InMemory, withMemory: true)
            .BuildServiceProvider();
        await using var _ = services;
        await services.GetRequiredService<DemoSeedData>().SeedAsync(x);
        var agent = services.GetRequiredService<AthenaAgent>();
        var calendar = services.GetRequiredService<ICalendarProvider>();
        Task<AssistantResponse> Ask(string text) => agent.HandleAsync(new UserRequest(text, new DateTimeOffset(x.ToDateTime(new TimeOnly(15, 0)))));

        llm.Call("create_event", """{"title":"Зустріч із Вадимом","start":"2026-12-02T19:00","duration_minutes":60,"participants":["Вадим"]}""")
            .Reply("Готово.");
        var created = await Ask("Признач на сьогодні зустріч із Вадимом щодо продукту");
        Assert.Null(created.ProposalId);
        var meeting = Assert.Single(await calendar.GetAsync(DateTime.MinValue, DateTime.MaxValue), e => e.Title == "Зустріч із Вадимом");

        var gym = (await calendar.GetAsync(DateTime.MinValue, DateTime.MaxValue)).Single(e => e.Title == DemoSeedData.Gym);
        llm.Call("move_event", $$"""{"event_id":"{{gym.Id}}","start":"2026-12-05T17:00"}""")
            .Call("move_event", $$"""{"event_id":"{{meeting.Id}}","start":"2026-12-02T18:00"}""")
            .Reply("");
        var proposal = await Ask("Перенеси зал на наступний вільний вечір, а зустріч заплануй раніше");

        Assert.NotNull(proposal.ProposalId);
        Assert.Contains("перенести «Спортзал»: 02.12 17:00–19:00 → 05.12 17:00–19:00", proposal.Text);
        Assert.Contains("перенести «Зустріч із Вадимом»: 02.12 19:00–20:00 → 02.12 18:00–19:00", proposal.Text);

        await Ask("так");

        var after = await calendar.GetAsync(DateTime.MinValue, DateTime.MaxValue);
        Assert.Equal(new DateTime(2026, 12, 5, 17, 0, 0), after.Single(e => e.Id == gym.Id).Start);
        Assert.Equal(new DateTime(2026, 12, 2, 18, 0, 0), after.Single(e => e.Id == meeting.Id).Start);
    }

    private static readonly DateOnly X = new(2026, 12, 2);

    /// <summary>Demo database at day X, 15:00, with the meeting already set for 19:00.</summary>
    private static async Task<(ServiceProvider Services, FakeLlmProvider Llm, string Gym)> DemoAsync()
    {
        var llm = new FakeLlmProvider();
        var services = new ServiceCollection()
            .AddSingleton<TimeProvider>(new ReferenceClock(X.ToDateTime(new TimeOnly(15, 0))))
            .AddSingleton<ILLMProvider>(llm)
            .AddSingleton<INotificationService>(new RecordingNotifications())
            .AddAthena(SqliteStorageProvider.InMemory, withMemory: true)
            .BuildServiceProvider();
        await services.GetRequiredService<DemoSeedData>().SeedAsync(X);
        var calendar = services.GetRequiredService<ICalendarProvider>();
        await calendar.AddAsync(new CalendarEvent("meet", "Зустріч із Вадимом", new DateTime(2026, 12, 2, 19, 0, 0),
            new DateTime(2026, 12, 2, 20, 0, 0), ["Вадим Коваленко"]));
        var gym = (await calendar.GetAsync(DateTime.MinValue, DateTime.MaxValue)).Single(e => e.Title == DemoSeedData.Gym);
        return (services, llm, gym.Id);
    }

    private static Task<AssistantResponse> AskAsync(ServiceProvider services, string text) =>
        services.GetRequiredService<AthenaAgent>().HandleAsync(
            new UserRequest(text, services.GetRequiredService<TimeProvider>().GetLocalNow()));

    private static async Task<(DateTime Gym, DateTime Meeting)> StartsAsync(ServiceProvider services, string gymId)
    {
        var events = await services.GetRequiredService<ICalendarProvider>().GetAsync(DateTime.MinValue, DateTime.MaxValue);
        return (events.Single(e => e.Id == gymId).Start, events.Single(e => e.Id == "meet").Start);
    }

    private const string MoveMeetingTo18 = """{"event_id":"meet","start":"2026-12-02T18:00"}""";

    private static string MoveGym(string id) => $$"""{"event_id":"{{id}}","start":"2026-12-05T17:00"}""";

    [Fact]
    public async Task MeetingMovedBeforeTheGymIsStillProposedAndDone()
    {
        var (services, llm, gym) = await DemoAsync();
        await using var _ = services;
        llm.Call("move_event", MoveMeetingTo18).Call("move_event", MoveGym(gym)).Reply("");

        var proposal = await AskAsync(services, "Перенеси зал, а зустріч зроби раніше");

        Assert.Contains("перенести «Зустріч із Вадимом»: 02.12 19:00–20:00 → 02.12 18:00–19:00", proposal.Text);
        Assert.Contains("перенести «Спортзал»: 02.12 17:00–19:00 → 05.12 17:00–19:00", proposal.Text);
        Assert.DoesNotContain("не вдалося", proposal.Text);
        // The meeting waited for the gym; the model was not told it failed.
        Assert.True(llm.Requests[1].History.Last().ToolResults![0].Success);

        var done = await AskAsync(services, "так");

        Assert.DoesNotContain("Не вдалося", done.Text);
        Assert.Equal((new DateTime(2026, 12, 5, 17, 0, 0), new DateTime(2026, 12, 2, 18, 0, 0)), await StartsAsync(services, gym));
    }

    [Fact]
    public async Task BothMovesInOneAnswerWorkInAnyOrderWithoutAsking()
    {
        var (services, llm, gym) = await DemoAsync();
        await using var _ = services;
        await services.GetRequiredService<IAutonomySettings>().SetAsync(ActionKind.MoveEvent, AutonomyMode.Auto);
        llm.Calls(("move_event", MoveMeetingTo18), ("move_event", MoveGym(gym))).Reply("Готово.");

        var response = await AskAsync(services, "Перенеси зал, а зустріч зроби раніше");

        Assert.Equal("Готово.", response.Text);
        Assert.All(response.ToolInvocations, i => Assert.True(i.Success));
        Assert.True(llm.Requests[1].History.Last().ToolResults!.All(r => r.Success));
        Assert.Equal((new DateTime(2026, 12, 5, 17, 0, 0), new DateTime(2026, 12, 2, 18, 0, 0)), await StartsAsync(services, gym));
    }

    [Fact]
    public async Task PastTimeIsReplacedByTheNearestOneThePersonPrefers()
    {
        var (services, llm, gym) = await DemoAsync();
        await using var _ = services;
        llm.Call("move_event", MoveGym(gym))
            .Call("move_event", """{"event_id":"meet","start":"2026-12-02T15:00"}""")
            .Reply("Не вдалося перенести зустріч.");

        var proposal = await AskAsync(services, "Перенеси зал, а зустріч зроби раніше");

        // Vadym prefers meetings after 18:00, and the gym frees 18:00 once it is moved.
        Assert.Contains("перенести «Зустріч із Вадимом»: 02.12 19:00–20:00 → 02.12 18:00–19:00 " +
            "(замість 02.12 15:00–16:00: цей час уже минув)", proposal.Text);
        Assert.Contains("перенести «Спортзал»", proposal.Text);

        await AskAsync(services, "так");

        Assert.Equal((new DateTime(2026, 12, 5, 17, 0, 0), new DateTime(2026, 12, 2, 18, 0, 0)), await StartsAsync(services, gym));
    }

    [Fact]
    public async Task BusyTimeWithoutTheOtherChangeGetsAnAlternative()
    {
        var (services, llm, gym) = await DemoAsync();
        await using var _ = services;
        llm.Call("move_event", MoveMeetingTo18).Reply("");

        var proposal = await AskAsync(services, "Зроби зустріч о 18");

        Assert.NotNull(proposal.ProposalId);
        Assert.Contains("(замість 02.12 18:00–19:00: цей час зайнятий — «Спортзал»)", proposal.Text);
        var pending = Assert.Single(services.GetRequiredService<SessionManager>().Pending);
        var start = DateTime.Parse(pending.Arguments["start"]!.ToString());
        Assert.True(start.TimeOfDay >= new TimeSpan(19, 0, 0), "not during the gym, not before 18:00");
    }

    private const string MeetingAt17 = """{"title":"Зустріч з Ванею","start":"2026-12-02T17:00","duration_minutes":120}""";

    /// <summary>
    /// Creating is done at once, moving waits for "yes": the meeting at the gym's time must wait for
    /// the same "yes" instead of failing, whatever the order and grouping of the calls.
    /// </summary>
    [Theory]
    [InlineData("together, create first")]
    [InlineData("separately, create first")]
    [InlineData("separately, move first")]
    public async Task EventAtTheTimeAProposalFreesWaitsForTheSameYes(string order)
    {
        var (services, llm, gym) = await DemoAsync();
        await using var _ = services;
        var create = ("create_event", MeetingAt17);
        var move = ("move_event", MoveGym(gym));
        var script = order switch
        {
            "together, create first" => llm.Calls(create, move),
            "separately, create first" => llm.Calls(create).Calls(move),
            _ => llm.Calls(move).Calls(create)
        };
        script.Reply("Не вдалося створити зустріч: час зайнятий.");

        var proposal = await AskAsync(services, "Признач зустріч з Ванею о 17 на дві години, а зал перенеси");

        Assert.NotNull(proposal.ProposalId);
        Assert.DoesNotContain("не вдалося", proposal.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("нова подія «Зустріч з Ванею»: 02.12 17:00–19:00", proposal.Text);
        Assert.Contains("перенести «Спортзал»: 02.12 17:00–19:00 → 05.12 17:00–19:00", proposal.Text);
        var calendar = services.GetRequiredService<ICalendarProvider>();
        Assert.DoesNotContain(await calendar.GetAsync(DateTime.MinValue, DateTime.MaxValue), e => e.Title == "Зустріч з Ванею");

        var done = await AskAsync(services, "так");

        Assert.DoesNotContain("Не вдалося", done.Text);
        var events = await calendar.GetAsync(DateTime.MinValue, DateTime.MaxValue);
        Assert.Equal(new DateTime(2026, 12, 5, 17, 0, 0), events.Single(e => e.Id == gym).Start);
        Assert.Equal(new DateTime(2026, 12, 2, 17, 0, 0), events.Single(e => e.Title == "Зустріч з Ванею").Start);
    }

    private const string MeetingTo17 = """{"event_id":"meet","start":"2026-12-02T17:00"}""";

    private static string GymTo19(string id) => $$"""{"event_id":"{{id}}","start":"2026-12-02T19:00"}""";

    /// <summary>
    /// Swapping two events: each blocks the other, so trying them one after another never helps;
    /// they are checked and done as a whole.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TwoEventsSwapPlacesAfterOneYes(bool together)
    {
        var (services, llm, gym) = await DemoAsync();
        await using var _ = services;
        var script = together
            ? llm.Calls(("move_event", GymTo19(gym)), ("move_event", MeetingTo17))
            : llm.Calls(("move_event", GymTo19(gym))).Calls(("move_event", MeetingTo17));
        script.Reply("");

        var proposal = await AskAsync(services, "Поміняй місцями зал і зустріч");

        Assert.DoesNotContain("не вдалося", proposal.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("перенести «Спортзал»: 02.12 17:00–19:00 → 02.12 19:00–21:00", proposal.Text);
        Assert.Contains("перенести «Зустріч із Вадимом»: 02.12 19:00–20:00 → 02.12 17:00–18:00", proposal.Text);

        var done = await AskAsync(services, "так");

        Assert.DoesNotContain("Не вдалося", done.Text);
        Assert.Equal((new DateTime(2026, 12, 2, 19, 0, 0), new DateTime(2026, 12, 2, 17, 0, 0)), await StartsAsync(services, gym));
    }

    [Fact]
    public async Task TwoEventsSwapPlacesWithoutAsking()
    {
        var (services, llm, gym) = await DemoAsync();
        await using var _ = services;
        await services.GetRequiredService<IAutonomySettings>().SetAsync(ActionKind.MoveEvent, AutonomyMode.Auto);
        llm.Calls(("move_event", GymTo19(gym)), ("move_event", MeetingTo17)).Reply("Готово.");

        var response = await AskAsync(services, "Поміняй місцями зал і зустріч");

        Assert.Equal("Готово.", response.Text);
        Assert.All(response.ToolInvocations, i => Assert.True(i.Success));
        Assert.Equal((new DateTime(2026, 12, 2, 19, 0, 0), new DateTime(2026, 12, 2, 17, 0, 0)), await StartsAsync(services, gym));
    }

    /// <summary>A change that does not fit even with the others done still fails, and nothing moves.</summary>
    [Fact]
    public async Task ChangesThatDoNotFitTogetherChangeNothing()
    {
        var (services, llm, gym) = await DemoAsync();
        await using var _ = services;
        await services.GetRequiredService<IAutonomySettings>().SetAsync(ActionKind.MoveEvent, AutonomyMode.Auto);
        // Each is blocked by the other, and the new times overlap too (18:00–18:30).
        llm.Calls(("move_event", """{"event_id":"meet","start":"2026-12-02T17:30"}"""),
            ("move_event", $$"""{"event_id":"{{gym}}","start":"2026-12-02T18:00"}""")).Reply("Ок.");

        var response = await AskAsync(services, "Переплутай усе");

        Assert.Contains("Увага, не вдалося:", response.Text);
        Assert.Equal((new DateTime(2026, 12, 2, 17, 0, 0), new DateTime(2026, 12, 2, 19, 0, 0)), await StartsAsync(services, gym));
    }

    /// <summary>Without a change that frees the time, creating still fails as before.</summary>
    [Fact]
    public async Task EventAtABusyTimeWithoutOtherChangesStillFails()
    {
        var (services, llm, _) = await DemoAsync();
        await using var __ = services;
        llm.Call("create_event", MeetingAt17).Reply("Час зайнятий.");

        var response = await AskAsync(services, "Признач зустріч з Ванею о 17 на дві години");

        Assert.Contains("Увага, не вдалося:", response.Text);
        Assert.False(llm.Requests[1].History.Last().ToolResults![0].Success);
    }

    [Fact]
    public async Task SeededDatabaseHasPeopleSettingsAndMarker()
    {
        var x = new DateOnly(2026, 12, 2);
        var services = new ServiceCollection()
            .AddSingleton<TimeProvider>(new ReferenceClock(x.ToDateTime(new TimeOnly(10, 0))))
            .AddAthena(SqliteStorageProvider.InMemory, withMemory: true)
            .BuildServiceProvider();
        await using var _ = services;

        await services.GetRequiredService<DemoSeedData>().SeedAsync(x);
        // SeedData must see the marker and add nothing.
        await services.GetRequiredService<SeedData>().EnsureSeededAsync();

        var events = await services.GetRequiredService<ICalendarProvider>().GetAsync(DateTime.MinValue, DateTime.MaxValue);
        Assert.Equal(DemoSeedData.Schedule(x).Count, events.Count);
        Assert.All(events, e => Assert.StartsWith("demo", e.Id));

        var people = await services.GetRequiredService<IPeopleDirectory>().GetAllAsync();
        Assert.Equal(7, people.Count);
        Assert.Contains(people, p => p.Name == "Вадим Коваленко" && p.Preferences.Contains("зустрічі з ним — не раніше 18:00"));

        var autonomy = services.GetRequiredService<IAutonomySettings>();
        Assert.Equal(AutonomyMode.Auto, await autonomy.GetAsync(ActionKind.CreateEvent));
        Assert.Equal(AutonomyMode.Ask, await autonomy.GetAsync(ActionKind.MoveEvent));
        Assert.Equal(AutonomyMode.Ask, await autonomy.GetAsync(ActionKind.DeleteEvent));
        Assert.Equal(AutonomyPreset.Custom, await autonomy.GetPresetAsync());
    }
}
