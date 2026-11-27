using Athena_Core.Core;
using Athena_Core.Modules.People;

namespace Athena_Tests;

public class ProfileTests
{
    private const string Routine = """{"kind":"routine","text":"по понеділках ходжу в зал о 19:00"}""";

    private static Task<Person> ProfileAsync(TestHost host) => host.Get<IPeopleDirectory>().GetProfileAsync();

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
        Assert.Contains("розклад: по понеділках ходжу в зал о 19:00", prompt);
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
        Assert.Empty((await ProfileAsync(host)).Routine);

        await host.Get<IAutonomySettings>().SetAsync(ActionKind.SavePerson, AutonomyMode.Ask);
        var proposal = await host.AskAsync("Все ж запам'ятай");

        Assert.Contains("ваш розклад: по понеділках", proposal.Text);
        Assert.Empty((await ProfileAsync(host)).Routine);
    }
}
