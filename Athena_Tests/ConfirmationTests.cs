using Athena_Core.Core;
using Athena_Core.Modules.People;

namespace Athena_Tests;

public class ConfirmationTests
{
    private const string NewPerson = """{"name":"Петро Сидоренко","phone":"+380 00 000 00 00","relation":"сусід"}""";
    private const string NewFact = """{"name":"Олена","fact":"любить зелений чай"}""";

    private static async Task<Person?> FindAsync(TestHost host, string name) =>
        (await host.Get<IPeopleDirectory>().GetAllAsync()).FirstOrDefault(p => p.Name == name);

    /// <summary>A host where saving people is set to "ask first".</summary>
    private static async Task<TestHost> CreateAskingAsync()
    {
        var host = await TestHost.CreateAsync();
        await host.Get<IAutonomySettings>().SetAsync(ActionKind.SavePerson, AutonomyMode.Ask);
        return host;
    }

    private static async Task<bool> KnowsGreenTeaAsync(TestHost host) =>
        (await FindAsync(host, "Олена Мельник"))!.Preferences.Contains("любить зелений чай");

    [Fact]
    public async Task PersonIsShownFirstAndSavedOnlyAfterYes()
    {
        await using var host = await CreateAskingAsync();
        host.Llm.Call("save_person", NewPerson).Reply("Перевірте дані.");

        var proposal = await host.AskAsync("Запиши сусіда Петра Сидоренка");

        Assert.Null(await FindAsync(host, "Петро Сидоренко"));
        Assert.Contains("нова людина «Петро Сидоренко»", proposal.Text);
        Assert.Contains("+380 00 000 00 00", proposal.Text);
        Assert.Contains("Підтвердити?", proposal.Text);
        Assert.Empty(proposal.ToolInvocations);

        var confirmed = await host.AskAsync("Так.");

        Assert.NotNull(await FindAsync(host, "Петро Сидоренко"));
        Assert.StartsWith("Виконано", confirmed.Text);
        Assert.Equal(0, confirmed.ModelCalls);
        Assert.True(Assert.Single(confirmed.ToolInvocations).Success);
    }

    [Theory]
    [InlineData("ні")]
    [InlineData("Не треба")]
    public async Task FactIsNotSavedAfterNo(string reply)
    {
        await using var host = await CreateAskingAsync();
        host.Llm.Call("add_person_fact", NewFact).Reply("");

        var proposal = await host.AskAsync("Запам'ятай, що Олена любить зелений чай");
        await host.AskAsync(reply);

        Assert.Contains("новий факт про «Олена Мельник»: любить зелений чай", proposal.Text);
        Assert.False(await KnowsGreenTeaAsync(host));
        Assert.Empty(host.Get<SessionManager>().Pending);
    }

    [Fact]
    public async Task AnotherMessageDropsTheProposal()
    {
        await using var host = await CreateAskingAsync();
        host.Llm.Call("add_person_fact", NewFact).Reply("").Reply("Нагадувань немає.").Reply("Що саме?");

        await host.AskAsync("Запам'ятай, що Олена любить зелений чай");
        await host.AskAsync("Які в мене нагадування?");
        await host.AskAsync("так");

        Assert.False(await KnowsGreenTeaAsync(host));
    }

    [Fact]
    public async Task ResetDropsTheProposalAndNothingReachesTheEpisodeLog()
    {
        await using var host = await CreateAskingAsync();
        host.Llm.Call("add_person_fact", NewFact).Reply("");
        await host.AskAsync("Запам'ятай, що Олена любить зелений чай");

        host.Get<SessionManager>().Reset();

        Assert.Empty(host.Get<SessionManager>().Pending);
        var context = await host.Get<IMemoryService>().GetRelevantContextAsync("Олена");
        Assert.DoesNotContain(context.Episodes, e => e.Contains("зелений чай"));
    }

    [Fact]
    public async Task NewPersonAndFactAboutThemAreConfirmedTogether()
    {
        await using var host = await CreateAskingAsync();
        host.Llm.Call("save_person", NewPerson)
            .Call("add_person_fact", """{"name":"Петро Сидоренко","fact":"має собаку"}""")
            .Reply("");

        await host.AskAsync("Запиши сусіда Петра Сидоренка, у нього є собака");
        await host.AskAsync("так");

        Assert.Contains("має собаку", (await FindAsync(host, "Петро Сидоренко"))!.Preferences);
    }

    [Fact]
    public async Task ModelsOwnClaimIsNotShownWhileNothingIsDone()
    {
        await using var host = await CreateAskingAsync();
        host.Llm.Call("add_person_fact", NewFact).Reply("Записала.");

        var proposal = await host.AskAsync("Запам'ятай, що Олена любить зелений чай");

        Assert.StartsWith("Потрібне ваше підтвердження:", proposal.Text);
        Assert.DoesNotContain("Записала", proposal.Text);
    }

    [Fact]
    public async Task ModelsTextIsHiddenAlsoWhenItOnlyReadBeforeProposing()
    {
        await using var host = await TestHost.CreateAsync();
        host.Llm.Call("get_events", """{"date_from":"2026-11-26"}""")
            .Call("delete_event", """{"event_id":"seed08"}""")
            .Reply("Не вдалося видалити подію.");

        var proposal = await host.AskAsync("Видали футбол");

        Assert.StartsWith("Потрібне ваше підтвердження:", proposal.Text);
        Assert.DoesNotContain("Не вдалося", proposal.Text);
    }

    [Fact]
    public async Task ButtonAnswersOnlyTheProposalItBelongsTo()
    {
        await using var host = await CreateAskingAsync();
        host.Llm.Call("add_person_fact", NewFact).Reply("")
            .Call("add_person_fact", """{"name":"Олена","fact":"має кота"}""").Reply("");
        var old = await host.AskAsync("Олена любить зелений чай");
        var current = await host.AskAsync("І ще в неї є кіт");
        var agent = host.Get<AthenaAgent>();

        Assert.Null(await agent.AnswerProposalAsync(old.ProposalId!, true));
        var confirmed = await agent.AnswerProposalAsync(current.ProposalId!, true);

        Assert.Contains("має кота", confirmed!.Text);
        Assert.NotNull(confirmed.ChangeId);
        Assert.False(await KnowsGreenTeaAsync(host));
        Assert.Null(await agent.AnswerProposalAsync(current.ProposalId!, true));
    }

    [Fact]
    public async Task FactAboutUnknownPersonFailsWithoutAProposal()
    {
        await using var host = await CreateAskingAsync();
        host.Llm.Call("add_person_fact", """{"name":"Борис","fact":"грає на гітарі"}""").Reply("Такої людини не знаю.");

        var response = await host.AskAsync("Борис грає на гітарі");

        Assert.DoesNotContain("Підтвердити?", response.Text);
        Assert.Empty(host.Get<SessionManager>().Pending);
    }
}
