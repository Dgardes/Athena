using Athena_Core.Core;
using Athena_Core.Modules;
using Athena_Core.Modules.People;

namespace Athena_Tests;

public class ProfileTests
{
    private const string Routine = """{"kind":"schedule","text":"по понеділках ходжу в зал о 19:00"}""";

    private static Task<UserContext> ContextAsync(TestHost host) => host.Get<IUserContext>().GetAsync();

    [Fact]
    public async Task FactsAboutTheUserAreSavedAndGivenToTheModelLater()
    {
        await using var host = await TestHost.CreateAsync();
        host.Llm.Call("save_user_fact", """{"kind":"name","text":"Тарас"}""")
            .Call("save_user_fact", Routine)
            .Reply("Запам'ятала.")
            .Reply("Вас звати Тарас.");

        await host.AskAsync("Мене звати Тарас, по понеділках ходжу в зал о 19:00");
        host.Get<SessionManager>().Reset();
        await host.AskAsync("Що ти про мене знаєш?");

        var prompt = host.Llm.Requests[^1].SystemPrompt;
        Assert.Contains("Профіль самого користувача", prompt);
        Assert.Contains("ім'я: Тарас", prompt);
        Assert.Contains("Розклад: по понеділках ходжу в зал о 19:00", prompt);
    }

    [Fact]
    public async Task ProfileIsNotCountedAmongPeople()
    {
        await using var host = await TestHost.CreateAsync();
        host.Llm.Call("save_user_fact", Routine).Reply("Добре.");
        await host.AskAsync("Запам'ятай мій розклад");

        var people = await host.Get<IPeopleDirectory>().GetAllAsync();

        Assert.Equal(7, people.Count);
        Assert.DoesNotContain(people, p => p.Id == Relation.User);
    }

    [Fact]
    public async Task SavingFollowsTheSettingAndCanBeUndone()
    {
        await using var host = await TestHost.CreateAsync();
        host.Llm.Call("save_user_fact", Routine).Reply("Добре.").Call("save_user_fact", Routine).Reply("");
        var saved = await host.AskAsync("Запам'ятай мій розклад");
        await host.Get<AthenaAgent>().UndoAsync(saved.ChangeId!);
        Assert.Empty((await ContextAsync(host)).Facts);

        await host.Get<IAutonomySettings>().SetAsync(ActionKind.SavePerson, AutonomyMode.Ask);
        var proposal = await host.AskAsync("Все ж запам'ятай");

        Assert.Contains("«Розклад»: по понеділках", proposal.Text);
        Assert.Empty((await ContextAsync(host)).Facts);
    }

    [Fact]
    public async Task OnlySummariesOfRelevantModulesReachThePrompt()
    {
        await using var host = await TestHost.CreateAsync();
        var context = host.Get<IUserContext>();
        await context.SaveAsync("Тарас",
        [
            (ContextModules.Work, "працюю тестувальником"),
            (ContextModules.Hobby, "збираю марки"),
            (ContextModules.Preferences, "каву п'ю без цукру")
        ]);
        host.Llm.Reply("Добре.").Reply("Усе.");

        await host.AskAsync("Як справи на роботі?");
        host.Get<SessionManager>().Reset();
        await host.AskAsync("Що ти про мене знаєш?");

        var work = host.Llm.Requests[0].SystemPrompt;
        Assert.Contains("Робота: працюю тестувальником", work);
        Assert.DoesNotContain("марки", work);
        Assert.DoesNotContain("без цукру", work);
        Assert.Contains("get_user_context", work);

        var all = host.Llm.Requests[1].SystemPrompt;
        Assert.Contains("марки", all);
        Assert.Contains("без цукру", all);

        var full = await host.ExecuteAsync(ModuleIds.People, "get_user_context", "{}");
        Assert.Contains("збираю марки", full.Content);
    }

    [Fact]
    public async Task SummariesStayShortAndFollowTheFacts()
    {
        await using var host = await TestHost.CreateAsync();
        var context = host.Get<IUserContext>();
        for (var i = 1; i <= 20; i++)
            Assert.True(await context.AddAsync(ContextModules.Work, $"робочий факт номер {i}"));
        Assert.False(await context.AddAsync(ContextModules.Work, "Робочий факт номер 1"));

        var stored = await context.GetAsync();
        var summary = stored.Summaries[ContextModules.Work];
        Assert.Equal(20, stored.Facts.Count);
        Assert.StartsWith("робочий факт номер 20", summary);
        Assert.Contains("ще фактів:", summary);
        Assert.True(summary.Length < UserContextStore.SummaryLength + 30, summary);

        await context.SaveAsync("", []);
        Assert.Empty((await context.GetAsync()).Summaries);
    }

    [Fact]
    public async Task CollectionCanBeSwitchedOff()
    {
        await using var host = await TestHost.CreateAsync();
        await host.Get<IUserContext>().SetCollectingAsync(false);
        host.Llm.Call("save_user_fact", Routine).Reply("Не записала.");

        var response = await host.AskAsync("Запам'ятай мій розклад");

        Assert.Contains("не викликай save_user_fact", host.Llm.Requests[0].SystemPrompt);
        Assert.Contains("вимкнено", response.Text);
        Assert.Empty((await ContextAsync(host)).Facts);
    }

    [Fact]
    public async Task ProfileOfTheEarlierVersionIsCarriedOver()
    {
        await using var host = await TestHost.CreateAsync();
        await host.Get<IStorageProvider>().SetAsync("people/user",
            new Person(Relation.User, "Тарас") { Routine = ["зал по понеділках"], Preferences = ["чай"] });

        var context = await ContextAsync(host);

        Assert.Equal("Тарас", context.Name);
        Assert.Equal([(ContextModules.Schedule, "зал по понеділках"), (ContextModules.Preferences, "чай")],
            context.Facts.Select(f => (f.Module, f.Text)));
    }

    [Fact]
    public async Task SwitchedOffMemoryGivesAndKeepsNothing()
    {
        await using var host = await TestHost.CreateAsync();
        await host.Get<IUserContext>().SaveAsync("Тарас", []);
        await host.Get<MemorySwitch>().SetAsync(false);
        host.Llm.Reply("Не знаю.").Reply("Знаю.");

        await host.AskAsync("Що ти знаєш про Вадима?");

        var request = host.Llm.Requests[0];
        Assert.DoesNotContain("Пам'ять про користувача", request.SystemPrompt);
        Assert.DoesNotContain("find_person", request.Tools);
        Assert.Contains("create_event", request.Tools);

        await host.Get<MemorySwitch>().SetAsync(true);
        host.Get<SessionManager>().Reset();
        await host.AskAsync("А тепер про Вадима?");

        Assert.Contains("find_person", host.Llm.Requests[1].Tools);
        Assert.Contains("Тарас", host.Llm.Requests[1].SystemPrompt);
        // The question asked while memory was off left no episode.
        Assert.DoesNotContain("Що ти знаєш про Вадима", host.Llm.Requests[1].SystemPrompt);
    }
}
