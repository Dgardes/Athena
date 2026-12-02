using Athena_Core.Core;
using Athena_Core.Modules.Calendar;
using Athena_Core.Modules.People;

namespace Athena_Tests;

public class RobustnessTests
{
    [Fact]
    public async Task EmptyAnswerIsAskedForOnceMore()
    {
        await using var host = await TestHost.CreateAsync();
        host.Llm.Reply("").Reply("Привіт!");

        var response = await host.AskAsync("Привіт");

        Assert.Equal("Привіт!", response.Text);
        Assert.Equal(2, response.ModelCalls);
    }

    [Fact]
    public async Task TwoEmptyAnswersGiveAClearMessage()
    {
        await using var host = await TestHost.CreateAsync();
        host.Llm.Reply("").Reply("");

        var response = await host.AskAsync("Привіт");

        Assert.Contains("порожню відповідь", response.Text);
        Assert.Contains("нічого не змінено", response.Text);
    }

    [Fact]
    public async Task FactBeforeTheNewPersonIsConfirmedTogether()
    {
        await using var host = await TestHost.CreateAsync();
        await host.Get<IAutonomySettings>().SetAsync(ActionKind.SavePerson, AutonomyMode.Ask);
        host.Llm.Call("add_person_fact", """{"name":"Петро Сидоренко","fact":"має собаку"}""")
            .Call("save_person", """{"name":"Петро Сидоренко"}""")
            .Reply("");

        var proposal = await host.AskAsync("Запиши Петра Сидоренка, у нього є собака");
        await host.AskAsync("так");

        Assert.Contains("новий факт про «Петро Сидоренко»", proposal.Text);
        var person = (await host.Get<IPeopleDirectory>().GetAllAsync()).Single(p => p.Name == "Петро Сидоренко");
        Assert.Contains("має собаку", person.Preferences);
    }

    [Theory]
    [InlineData("віддає перевагу зустрічам увечері, після 18:00", "18:00", null)]
    [InlineData("зручно зустрічатися зранку, до 12:00", null, "12:00")]
    [InlineData("консультації проводить удень, з 14:00 до 17:00", "14:00", "17:00")]
    [InlineData("зручно зустрічатися в обід, о 12:00–14:00", "12:00", "14:00")]
    [InlineData("зустрічі з ним — не раніше 18.00", "18:00", null)]
    [InlineData("дзвонити не пізніше 21:30", null, "21:30")]
    [InlineData("любить каву без цукру", null, null)]
    [InlineData("зустрічі з ним зазвичай тривають 1 годину", null, null)]
    public void PreferredHoursAreRead(string preference, string? after, string? before)
    {
        var (from, to) = PreferenceWindow.Parse(preference);

        Assert.Equal(after is null ? null : TimeSpan.Parse(after), from);
        Assert.Equal(before is null ? null : TimeSpan.Parse(before), to);
    }

    [Fact]
    public async Task RequestAboutSomeoneElseGetsNoOtherBirthdays()
    {
        // Olena's birthday (02.12) is in the coming week; Vadym's is unknown.
        await using var host = await TestHost.CreateAsync();
        var injector = host.Get<MemoryInjector>();

        var aboutVadym = await injector.BuildSystemPromptAsync("Признач зустріч із Вадимом");
        var vadym = aboutVadym.Split('\n').Single(l => l.Contains("Вадим Коваленко |"));
        Assert.DoesNotContain("народження", vadym);
        Assert.DoesNotContain("Дні народження", aboutVadym);

        var aboutOlena = await injector.BuildSystemPromptAsync("Признач зустріч з Оленою");
        Assert.Contains("Олена Мельник — 2 грудня", aboutOlena);
        Assert.DoesNotContain("Ігор Ткаченко — 29 листопада", aboutOlena);

        Assert.Contains("Ігор Ткаченко — 29 листопада; Олена Мельник — 2 грудня",
            await injector.BuildSystemPromptAsync("Привіт"));
    }
}
