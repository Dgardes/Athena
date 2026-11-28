using System.Text;

namespace Athena_Core.Core;

// Zero is the default of each setting.

public enum Tone { Friendly, Reserved }

public enum AddressForm { Informal, Formal }

public enum Proactivity { Moderate, Off }

/// <summary>How the assistant talks and whether it suggests anything unasked.</summary>
public sealed record AssistantCharacter(Tone Tone, AddressForm Address, Proactivity Proactivity)
{
    public static AssistantCharacter Default { get; } = new(Tone.Friendly, AddressForm.Informal, Proactivity.Moderate);
}

public interface ICharacterSettings
{
    Task<AssistantCharacter> GetAsync(CancellationToken ct = default);

    Task SetAsync(AssistantCharacter character, CancellationToken ct = default);
}

public sealed class StoredCharacterSettings(IStorageProvider storage) : ICharacterSettings
{
    private const string Key = "settings/character";

    public async Task<AssistantCharacter> GetAsync(CancellationToken ct = default) =>
        await storage.GetAsync<AssistantCharacter>(Key, ct) ?? AssistantCharacter.Default;

    public Task SetAsync(AssistantCharacter character, CancellationToken ct = default) =>
        storage.SetAsync(Key, character, ct);
}

/// <summary>The part of the system prompt built from the character settings.</summary>
public static class CharacterPrompt
{
    public static string Build(AssistantCharacter character)
    {
        var informal = character.Address == AddressForm.Informal;
        var prompt = new StringBuilder();
        prompt.AppendLine(informal
            ? "Звертайся до користувача на «ти»."
            : "Звертайся до користувача на «Ви» (з великої літери).");

        if (character.Tone == Tone.Reserved)
        {
            prompt.AppendLine("Тон стриманий: сухо й по суті, без емоцій, жартів і оцінок.");
        }
        else
        {
            var example = informal
                ? "«Готово — Вадим о 18:00, як він любить. Після цього вечір у тебе вільний.»"
                : "«Готово — Вадим о 18:00, як він любить. Після цього вечір у Вас вільний.»";
            prompt.AppendLine(
                "Тон дружній: ти — Athena, богиня мудрості: спокійна, зібрана, тепла, з легкою іронією.");
            prompt.AppendLine(
                "Відповідай не довше, ніж стримано: щонайбільше одна жива фраза, без порожніх формул " +
                "(«Звичайно! Із задоволенням допоможу!») і без лестощів.");
            prompt.AppendLine(
                "Жодних жартів та іронії, коли просиш підтвердження, щось видаляєш, повідомляєш про помилку " +
                "чи говориш про прострочені задачі: там лише спокій і ясність.");
            prompt.AppendLine($"Приклад. Стримано: «Подію створено: зустріч з Вадимом, 28.11 18:00–19:00.» Дружньо: {example}");
        }

        if (character.Proactivity == Proactivity.Off)
        {
            prompt.AppendLine("Не додавай підказок з власної ініціативи: відповідай лише на те, про що просили.");
        }
        else
        {
            prompt.AppendLine(
                "Проактивність помірна: щонайбільше одна підказка на відповідь і лише тоді, коли вона випливає " +
                "з пам'яті чи календаря: вільний час після події; день народження людини в найближчі 7 днів; " +
                "накладання подій; вподобання людини, якого запит не врахував.");
            prompt.AppendLine(
                "Підказка — це пропозиція чи запитання (наприклад, «нагадати про подарунок?»), а не дія: " +
                "не викликай для неї інструментів, доки користувач не погодиться.");
            prompt.AppendLine("Якщо доречної підказки немає — нічого не додавай. Загальних пропозицій допомоги не роби.");
        }

        return prompt.ToString();
    }
}
