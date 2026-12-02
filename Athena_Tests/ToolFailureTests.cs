using System.Text.Json.Nodes;
using Athena_Core.Core;
using Microsoft.Extensions.DependencyInjection;

namespace Athena_Tests;

public class ToolFailureTests
{
    /// <summary>A tool that always fails, either with a result or with an exception.</summary>
    private sealed class BrokenModule : IModule
    {
        public string Id => "test.broken";

        public string Name => "Broken";

        public IReadOnlyList<ToolDefinition> GetTools() =>
        [
            new("get_weather", "Погода", new JsonObject { ["type"] = "object" }) { Label = "запит погоди" }
        ];

        public Task<ModuleResult> ExecuteAsync(string toolName, JsonObject parameters, IModuleContext ctx, CancellationToken ct = default) =>
            parameters["throw"] is null
                ? Task.FromResult(ModuleResult.Fail("Сервіс недоступний."))
                : throw new InvalidOperationException("boom");
    }

    private static Task<TestHost> CreateAsync() =>
        TestHost.CreateAsync(configure: services => services.AddSingleton<IModule, BrokenModule>());

    [Theory]
    [InlineData("{}", "Сервіс недоступний.")]
    [InlineData("""{"throw":true}""", "boom")]
    public async Task UserIsToldAboutTheFailureEvenWhenTheModelGuesses(string arguments, string error)
    {
        await using var host = await CreateAsync();
        host.Llm.Call("get_weather", arguments).Reply("Зараз сонячно.");

        var response = await host.AskAsync("Яка погода?");

        Assert.Contains("Увага, не вдалося:", response.Text);
        Assert.Contains("запит погоди", response.Text);
        Assert.Contains(error, response.Text);
        var seenByModel = Assert.Single(host.Llm.Requests[1].History.Last().ToolResults!);
        Assert.False(seenByModel.Success);
        Assert.Contains("Не вгадуй результат", seenByModel.Content);
    }

    [Fact]
    public async Task NoNoticeWhenTheSameActionSucceedsOnRetry()
    {
        await using var host = await CreateAsync();
        host.Llm.Call("create_event", """{"title":"Дзвінок","start":"2026-11-26T17:30","duration_minutes":30}""")
            .Call("create_event", """{"title":"Дзвінок","start":"2026-11-26T21:00","duration_minutes":30}""")
            .Reply("Призначено на 21:00.");

        var response = await host.AskAsync("Признач дзвінок увечері");

        Assert.Equal("Призначено на 21:00.", response.Text);
    }

    [Fact]
    public async Task FailureStaysReportedWhenOnlyAnotherActionSucceeds()
    {
        await using var host = await CreateAsync();
        host.Llm.Call("create_event", """{"title":"Робота","start":"2026-11-26T08:00","duration_minutes":60}""")
            .Call("create_event", """{"title":"Дзвінок","start":"2026-11-26T21:00","duration_minutes":30}""")
            .Reply("Все зроблено.");

        var response = await host.AskAsync("Постав роботу й дзвінок");

        Assert.Contains("створення події «Робота»", response.Text);
        Assert.DoesNotContain("«Дзвінок»", response.Text);
        // The failed change also gets the closest workable time, to be confirmed.
        // 09:00–13:00 is past or busy (classes 10:00–13:00), so the closest free hour is 13:00.
        Assert.Contains("нова подія «Робота»: 26.11 13:00–14:00 (замість 26.11 08:00–09:00: цей час уже минув)", response.Text);
        Assert.NotNull(response.ProposalId);
    }
}
