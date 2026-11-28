using Athena_Core.Modules.People;

namespace Athena_Tests;

public class PersonCategoryTests
{
    [Fact]
    public async Task OwnCategoriesCanBeAddedRenamedAndDeleted()
    {
        await using var host = await TestHost.CreateAsync();
        var store = host.Get<IPersonCategoryStore>();
        var editor = host.Get<IPeopleEditor>();
        var directory = host.Get<IPeopleDirectory>();
        async Task<Person> Vadym() => (await directory.GetAllAsync()).Single(p => p.Id == "p-vadym");
        async Task<string> GroupOfVadym() => PeopleBrowser.CategoryOf(await Vadym(), await store.GetAllAsync());

        Assert.Null(await store.SaveAsync(new PersonCategory("", "Спортзал", "#8FD174")));
        Assert.NotNull(await store.SaveAsync(new PersonCategory("", "спортзал", "#8FD174")));
        Assert.Equal("Інші", (await store.GetAllAsync())[^1].Name);

        await editor.SavePersonAsync(await Vadym() with { Category = "Спортзал" });
        var own = (await store.GetAllAsync()).Single(c => c.Name == "Спортзал");
        Assert.Null(await store.SaveAsync(own with { Name = "Зал" }));
        Assert.Equal("Зал", await GroupOfVadym());

        Assert.Null(await store.DeleteAsync(own.Id));
        Assert.Null((await Vadym()).Category);
        Assert.Equal("Замовники", await GroupOfVadym());
    }

    [Fact]
    public async Task GroupingByRelationFollowsARenameAndOthersStays()
    {
        await using var host = await TestHost.CreateAsync();
        var store = host.Get<IPersonCategoryStore>();
        var vadym = (await host.Get<IPeopleDirectory>().GetAllAsync()).Single(p => p.Id == "p-vadym");
        var clients = (await store.GetAllAsync()).Single(c => c.Id == PersonCategory.Clients);

        await store.SaveAsync(clients with { Name = "Клієнти" });
        Assert.Equal("Клієнти", PeopleBrowser.CategoryOf(vadym, await store.GetAllAsync()));

        await store.DeleteAsync(PersonCategory.Clients);
        Assert.Equal("Інші", PeopleBrowser.CategoryOf(vadym, await store.GetAllAsync()));
        Assert.NotNull(await store.DeleteAsync(PersonCategory.Others));
    }
}
