using System.Text.Json.Nodes;
using Athena_Core.Core;
using Athena_Core.Modules;
using Athena_Core.Modules.Calendar;

namespace Athena_Tests;

public class CategoryTests
{
    private static async Task<CalendarEvent> EventAsync(TestHost host, string title) =>
        (await host.Get<ICalendarProvider>().GetAsync(TestHost.Now.Date, TestHost.Now.AddDays(10)))
            .First(e => e.Title == title);

    [Fact]
    public async Task TheModelIsToldTheCategoriesAndTheEventGetsOne()
    {
        await using var host = await TestHost.CreateAsync();
        Assert.Null(await host.Get<ICategoryStore>().SaveAsync(new EventCategory("", "Спорт", "#2AA79B")));
        host.Llm.Call("create_event", """{"title":"Біг","start":"2026-11-29T08:00","duration_minutes":30,"category":"спорт"}""")
            .Reply("Готово.");

        await host.AskAsync("Постав пробіжку в неділю зранку");

        Assert.Contains("Категорії подій: ", host.Llm.Requests[0].SystemPrompt);
        Assert.Contains("Спорт", host.Llm.Requests[0].SystemPrompt);
        var category = (await host.Get<ICategoryStore>().GetAllAsync()).Single(c => c.Name == "Спорт");
        Assert.Equal(category.Id, (await EventAsync(host, "Біг")).CategoryId);
    }

    [Fact]
    public async Task UnknownCategoryIsRefusedAndCategoryAloneCanChange()
    {
        await using var host = await TestHost.CreateAsync();
        var refused = await host.ExecuteAsync(ModuleIds.Calendar, "create_event",
            """{"title":"Біг","start":"2026-11-29T08:00","duration_minutes":30,"category":"Космос"}""");
        Assert.False(refused.Success);
        Assert.Contains("Робота", refused.Content);

        var lunch = await EventAsync(host, "Обід із Софією");
        var changed = await host.ExecuteAsync(ModuleIds.Calendar, "move_event",
            new JsonObject { ["event_id"] = lunch.Id, ["category"] = "Хобі" }.ToJsonString());

        Assert.True(changed.Success, changed.Content);
        var after = await EventAsync(host, "Обід із Софією");
        Assert.Equal(("cat-hobby", lunch.Start), (after.CategoryId, after.Start));

        var listed = await host.ExecuteAsync(ModuleIds.Calendar, "get_events",
            """{"date_from":"2026-11-27","date_to":"2026-12-06"}""");
        Assert.Contains("\"Category\":\"Хобі\"", listed.Content);
    }

    [Fact]
    public async Task CategoriesAreValidatedAndDefaultsAreNotRestored()
    {
        await using var host = await TestHost.CreateAsync();
        var store = host.Get<ICategoryStore>();

        Assert.NotNull(await store.SaveAsync(new EventCategory("", "робота", "#000000")));
        Assert.NotNull(await store.SaveAsync(new EventCategory("", "Нова", "red")));
        Assert.NotNull(await store.SaveAsync(new EventCategory("", " ", "#000000")));

        await store.DeleteAsync("cat-work");
        await store.EnsureDefaultsAsync();
        Assert.Equal(3, (await store.GetAllAsync()).Count);
    }
}
