using Athena_Core.Core;
using Athena_Core.Modules.People;

namespace Athena_Tests;

public class MemoryTests
{
    [Theory]
    [InlineData("Признач зустріч із Вадимом цього тижня", "Вадим Коваленко")]
    [InlineData("Що я обіцяв Андрію?", "Андрій Шевченко")]
    [InlineData("Поговорити з Оленою про API", "Олена Мельник")]
    [InlineData("Подзвонити мамі", "Наталія Гончар")]
    [InlineData("Коли зустрітися із замовником?", "Вадим Коваленко")]
    [InlineData("Хто захоплюється кібербезпекою?", "Ігор Ткаченко")]
    public async Task FindsPersonByInflectedNameRelationOrKeyword(string query, string expected)
    {
        await using var host = await TestHost.CreateAsync();

        var found = await host.Get<PeopleModule>().SearchAsync(query);

        Assert.Equal(expected, Assert.Single(found).Name);
    }

    [Fact]
    public async Task UnrelatedRequestFindsNobody()
    {
        await using var host = await TestHost.CreateAsync();

        Assert.Empty(await host.Get<PeopleModule>().SearchAsync("Постав нагадування на завтра о 10:00"));
    }

    [Fact]
    public async Task SnapshotContainsPersonEpisodeAndUpcomingEvents()
    {
        await using var host = await TestHost.CreateAsync();

        var snapshot = await host.Get<IMemoryService>().GetRelevantContextAsync("Зустріч із Вадимом");

        Assert.Contains("увечері", Assert.Single(snapshot.People));
        Assert.Contains(snapshot.Episodes, e => e.Contains("демо модуля звітів"));
        Assert.Contains(snapshot.UpcomingEvents, e => e.Contains("Футбол з Андрієм"));
    }

    [Fact]
    public async Task StoredEpisodeIsRecalledForTheSamePerson()
    {
        await using var host = await TestHost.CreateAsync();
        var memory = host.Get<IMemoryService>();
        var clock = host.Get<TimeProvider>();

        await memory.StoreEpisodeAsync(new Episode(clock.GetLocalNow(), "Софії сподобався новий макет", "Занотовано."));
        var snapshot = await memory.GetRelevantContextAsync("Що з Софією?");

        Assert.Contains(snapshot.Episodes, e => e.Contains("новий макет"));
    }

    [Fact]
    public async Task NullMemoryReturnsNothing()
    {
        var memory = new NullMemoryService();
        await memory.StoreEpisodeAsync(new Episode(DateTimeOffset.Now, "Вадим", "ok"));

        Assert.True((await memory.GetRelevantContextAsync("Вадим")).IsEmpty);
    }

    [Fact]
    public async Task WithoutMemoryTheModelSeesNeitherSnapshotNorPeopleTools()
    {
        await using var host = await TestHost.CreateAsync(withMemory: false);
        host.Llm.Reply("Хто такий Вадим?");

        await host.AskAsync("Признач зустріч із Вадимом");

        var request = Assert.Single(host.Llm.Requests);
        Assert.IsType<NullMemoryService>(host.Get<IMemoryService>());
        Assert.DoesNotContain("Пам'ять про користувача", request.SystemPrompt);
        Assert.DoesNotContain("find_person", request.Tools);
        Assert.Contains("create_event", request.Tools);
    }

    [Fact]
    public async Task WithMemoryTheSnapshotIsInjectedIntoTheSystemPrompt()
    {
        await using var host = await TestHost.CreateAsync();
        host.Llm.Reply("Гаразд.");

        await host.AskAsync("Признач зустріч із Вадимом");

        var request = Assert.Single(host.Llm.Requests);
        Assert.Contains("Вадим Коваленко", request.SystemPrompt);
        Assert.Contains("find_person", request.Tools);
    }
}
