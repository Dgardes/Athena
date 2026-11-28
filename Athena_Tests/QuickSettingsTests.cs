using Athena_Core.Core;
using Athena_Core.Modules.People;

namespace Athena_Tests;

public class QuickSettingsTests
{
    [Fact]
    public async Task GeneralModeSetsEveryKindAndMixedSettingsAreCustom()
    {
        await using var host = await TestHost.CreateAsync();
        var settings = host.Get<IAutonomySettings>();

        // Out of the box only deletion asks, so the kinds differ.
        Assert.Equal(AutonomyPreset.Custom, await settings.GetPresetAsync());

        foreach (var preset in new[] { AutonomyPreset.RepliesOnly, AutonomyPreset.AlwaysAsk, AutonomyPreset.Autonomous })
        {
            await settings.SetPresetAsync(preset);
            Assert.Equal(preset, await settings.GetPresetAsync());
        }

        await settings.SetAsync(ActionKind.Reminder, AutonomyMode.Ask);
        Assert.Equal(AutonomyPreset.Custom, await settings.GetPresetAsync());
        await settings.SetPresetAsync(AutonomyPreset.Custom);
        Assert.Equal(AutonomyMode.Auto, await settings.GetAsync(ActionKind.SavePerson));
    }

    [Fact]
    public async Task RepliesOnlyChangesNothingAndSaysSo()
    {
        await using var host = await TestHost.CreateAsync();
        await host.Get<IAutonomySettings>().SetPresetAsync(AutonomyPreset.RepliesOnly);
        var before = (await host.Get<IPeopleDirectory>().GetAllAsync()).Count;
        host.Llm.Call("save_person", """{"name":"Петро Гук"}""").Reply("Додано.");

        var response = await host.AskAsync("Додай Петра Гука");

        Assert.Equal(before, (await host.Get<IPeopleDirectory>().GetAllAsync()).Count);
        Assert.Null(response.ProposalId);
        Assert.Null(response.ChangeId);
        // The program's own notice follows whatever the model claimed.
        Assert.Contains("заборонив", response.Text);
    }
}
