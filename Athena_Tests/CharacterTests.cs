using Athena_Core.Core;

namespace Athena_Tests;

public class CharacterTests
{
    public static TheoryData<Tone, AddressForm, Proactivity> AllCombinations()
    {
        var data = new TheoryData<Tone, AddressForm, Proactivity>();
        foreach (var tone in Enum.GetValues<Tone>())
            foreach (var address in Enum.GetValues<AddressForm>())
                foreach (var proactivity in Enum.GetValues<Proactivity>())
                    data.Add(tone, address, proactivity);
        return data;
    }

    [Theory]
    [MemberData(nameof(AllCombinations))]
    public async Task PromptFollowsEveryCombinationOfSettings(Tone tone, AddressForm address, Proactivity proactivity)
    {
        await using var host = await TestHost.CreateAsync();
        await host.Get<ICharacterSettings>().SetAsync(new AssistantCharacter(tone, address, proactivity));

        var prompt = await host.Get<MemoryInjector>().BuildSystemPromptAsync("Привіт");

        Assert.Equal(address == AddressForm.Informal, prompt.Contains("на «ти»"));
        Assert.Equal(address == AddressForm.Formal, prompt.Contains("на «Ви»"));
        Assert.Equal(tone == Tone.Reserved, prompt.Contains("Тон стриманий"));
        Assert.Equal(tone == Tone.Friendly, prompt.Contains("Тон дружній"));
        Assert.Equal(tone == Tone.Friendly, prompt.Contains("Жодних жартів"));
        Assert.Equal(proactivity == Proactivity.Moderate, prompt.Contains("щонайбільше одна підказка"));
        Assert.Equal(proactivity == Proactivity.Off, prompt.Contains("Не додавай підказок"));
        // The example speaks to the user the chosen way.
        if (tone == Tone.Friendly)
            Assert.Contains(address == AddressForm.Informal ? "у тебе вільний" : "у Вас вільний", prompt);
    }

    [Fact]
    public async Task FriendlyInformalAndModerateAreTheDefaults()
    {
        await using var host = await TestHost.CreateAsync();

        Assert.Equal(new AssistantCharacter(Tone.Friendly, AddressForm.Informal, Proactivity.Moderate),
            await host.Get<ICharacterSettings>().GetAsync());
    }

    [Fact]
    public async Task ComingBirthdaysReachThePromptOnlyWithMemory()
    {
        // The seeded birthdays of Ihor (29.11) and Olena (02.12) are within a week of 26.11.
        await using var host = await TestHost.CreateAsync();

        var prompt = await host.Get<MemoryInjector>().BuildSystemPromptAsync("Привіт");
        Assert.Contains("Ігор Ткаченко — 29 листопада; Олена Мельник — 2 грудня", prompt);

        await host.Get<MemorySwitch>().SetAsync(false);
        Assert.DoesNotContain("Дні народження", await host.Get<MemoryInjector>().BuildSystemPromptAsync("Привіт"));
    }
}
