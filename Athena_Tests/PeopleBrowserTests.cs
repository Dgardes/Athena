using Athena_Core.Core;
using Athena_Core.Modules.People;

namespace Athena_Tests;

public class PeopleBrowserTests
{
    private static async Task<(TestHost Host, IReadOnlyList<Person> People, IReadOnlyList<CalendarEvent> Events)> LoadAsync()
    {
        var host = await TestHost.CreateAsync();
        var people = await host.Get<IPeopleDirectory>().GetAllAsync();
        var events = await host.Get<ICalendarProvider>().GetAsync(DateTime.MinValue, DateTime.MaxValue);
        return (host, people, events);
    }

    [Fact]
    public async Task TodaysParticipantsComeFirstAndCategoriesFollowTheRelation()
    {
        var (host, people, events) = await LoadAsync();
        await using var _ = host;

        var all = PeopleBrowser.Browse(people, events, TestHost.Now);

        // Thursday: Olena at 14:00 and Andriy at 17:00.
        Assert.Equal(["Андрій Шевченко", "Олена Мельник"], all.Take(2).Select(m => m.Person.Name));
        Assert.NotNull(all[0].Today);
        Assert.Null(all[2].Today);
        Assert.Equal(PeopleBrowser.Family, all.Single(m => m.Person.Id == "p-natalia").Category);
        Assert.Equal(PeopleBrowser.Clients, all.Single(m => m.Person.Id == "p-vadym").Category);
        Assert.Equal(PeopleBrowser.Family,
            PeopleBrowser.CategoryOf(new Person("x", "Х") { Relations = [new Relation(Relation.User, "дружина")] }));
        Assert.Single(PeopleBrowser.Browse(people, events, TestHost.Now, category: PeopleBrowser.Clients));
    }

    [Fact]
    public async Task SearchLooksAtContactsAndSaysWhereItFound()
    {
        var (host, people, events) = await LoadAsync();
        await using var _ = host;

        PersonMatch One(string search) => Assert.Single(PeopleBrowser.Browse(people, events, TestHost.Now, search));

        Assert.Null(One("вадим").FoundIn);
        Assert.Null(One("Мама").FoundIn);
        Assert.StartsWith("телефон", One("501112233").FoundIn);
        Assert.StartsWith("telegram", One("@sofia_d").FoundIn);
        Assert.StartsWith("пошта", One("m.bondar").FoundIn);
        Assert.Empty(PeopleBrowser.Browse(people, events, TestHost.Now, "немає такого"));
    }

    [Fact]
    public async Task BirthdaysAreOrderedByTheNearestOne()
    {
        var (host, people, _) = await LoadAsync();
        await using var __ = host;

        var order = PeopleBrowser.Browse(people, [], TestHost.Now, sort: PeopleSort.Birthday).Select(m => m.Person.Id);

        // 29.11, 02.12, 07.03, 18.04, then those without a birthday.
        Assert.Equal(["p-ihor", "p-olena", "p-natalia", "p-andriy"], order.Take(4));
    }

    [Fact]
    public async Task ManualChangesKeepNamesUniqueAndDeletionRemovesLinks()
    {
        await using var host = await TestHost.CreateAsync();
        var editor = host.Get<IPeopleEditor>();
        var directory = host.Get<IPeopleDirectory>();

        Assert.NotNull(await editor.SavePersonAsync(new Person("", "  ")));
        Assert.NotNull(await editor.SavePersonAsync(new Person("", "олена мельник")));
        Assert.Null(await editor.SavePersonAsync(new Person("", "Максим Дуб")));
        var added = (await directory.GetAllAsync()).Single(p => p.Name == "Максим Дуб");
        Assert.NotNull(added.UpdatedAt);

        await editor.DeletePersonAsync("p-olena");

        var sofia = (await directory.GetAllAsync()).Single(p => p.Id == "p-sofia");
        Assert.DoesNotContain(sofia.Relations, r => r.PersonId == "p-olena");
        Assert.Equal(7, (await directory.GetAllAsync()).Count);
    }
}
