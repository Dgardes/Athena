namespace Athena_Core.Core;

/// <summary>Kinds of changes the assistant can make, each with its own autonomy setting.</summary>
public enum ActionKind { SavePerson, CreateEvent, MoveEvent, DeleteEvent, Reminder }

public enum AutonomyMode
{
    /// <summary>Show what would change and wait for the user's "yes".</summary>
    Ask,

    /// <summary>Do it at once; the user can undo it afterwards.</summary>
    Auto,

    /// <summary>The assistant does not make this kind of change at all.</summary>
    Off
}

/// <summary>One mode for all kinds of actions; Custom when they differ.</summary>
public enum AutonomyPreset { RepliesOnly, AlwaysAsk, Autonomous, Custom }

public static class AutonomyPresets
{
    private static AutonomyMode? ModeOf(AutonomyPreset preset) => preset switch
    {
        AutonomyPreset.RepliesOnly => AutonomyMode.Off,
        AutonomyPreset.AlwaysAsk => AutonomyMode.Ask,
        AutonomyPreset.Autonomous => AutonomyMode.Auto,
        _ => null
    };

    public static async Task<AutonomyPreset> GetPresetAsync(this IAutonomySettings settings, CancellationToken ct = default)
    {
        var modes = new HashSet<AutonomyMode>();
        foreach (var kind in Enum.GetValues<ActionKind>())
            modes.Add(await settings.GetAsync(kind, ct));

        return modes.Count > 1
            ? AutonomyPreset.Custom
            : Enum.GetValues<AutonomyPreset>().First(p => ModeOf(p) == modes.Single());
    }

    /// <summary>Sets every kind of action; Custom changes nothing.</summary>
    public static async Task SetPresetAsync(this IAutonomySettings settings, AutonomyPreset preset, CancellationToken ct = default)
    {
        if (ModeOf(preset) is not { } mode)
            return;

        foreach (var kind in Enum.GetValues<ActionKind>())
            await settings.SetAsync(kind, mode, ct);
    }
}

public interface IAutonomySettings
{
    Task<AutonomyMode> GetAsync(ActionKind kind, CancellationToken ct = default);

    Task SetAsync(ActionKind kind, AutonomyMode mode, CancellationToken ct = default);
}

/// <summary>Settings kept in the application storage. Only deletion asks by default.</summary>
public sealed class StoredAutonomySettings(IStorageProvider storage) : IAutonomySettings
{
    private const string Key = "settings/autonomy";

    public static AutonomyMode Default(ActionKind kind) =>
        kind == ActionKind.DeleteEvent ? AutonomyMode.Ask : AutonomyMode.Auto;

    public async Task<AutonomyMode> GetAsync(ActionKind kind, CancellationToken ct = default)
    {
        var stored = await storage.GetAsync<Dictionary<string, string>>(Key, ct);
        return stored is not null && stored.TryGetValue(kind.ToString(), out var text)
            && Enum.TryParse<AutonomyMode>(text, out var mode)
            ? mode
            : Default(kind);
    }

    public async Task SetAsync(ActionKind kind, AutonomyMode mode, CancellationToken ct = default)
    {
        var stored = await storage.GetAsync<Dictionary<string, string>>(Key, ct) ?? [];
        stored[kind.ToString()] = mode.ToString();
        await storage.SetAsync(Key, stored, ct);
    }
}

/// <summary>
/// "/settings" and "/set" typed by the user. Handled by the program, never by the model,
/// so the assistant cannot widen its own permissions.
/// </summary>
public sealed class SettingsCommands(IAutonomySettings settings)
{
    private static readonly (string Name, ActionKind Kind, string Title)[] Items =
    [
        ("save-person", ActionKind.SavePerson, "збереження людей і фактів"),
        ("create-event", ActionKind.CreateEvent, "створення подій"),
        ("move-event", ActionKind.MoveEvent, "перенесення подій"),
        ("delete-event", ActionKind.DeleteEvent, "видалення подій"),
        ("reminders", ActionKind.Reminder, "нагадування")
    ];

    /// <returns>The reply to show, or null when the text is not a settings command.</returns>
    public async Task<string?> TryHandleAsync(string text, CancellationToken ct = default)
    {
        var words = text.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        switch (words)
        {
            case ["/settings"]:
                return await ListAsync(ct);
            case ["/set", var name, var value]:
                var item = Items.FirstOrDefault(i => i.Name == name);
                AutonomyMode? mode = value switch
                {
                    "ask" => AutonomyMode.Ask,
                    "auto" => AutonomyMode.Auto,
                    "off" => AutonomyMode.Off,
                    _ => null
                };
                if (item.Name is null || mode is null)
                    return Usage;

                await settings.SetAsync(item.Kind, mode.Value, ct);
                return await ListAsync(ct);
            case ["/set", ..]:
                return Usage;
            default:
                return null;
        }
    }

    private static string Usage =>
        $"Формат: /set <дія> ask|auto|off. Дії: {string.Join(", ", Items.Select(i => i.Name))}.";

    private async Task<string> ListAsync(CancellationToken ct)
    {
        var lines = new List<string> { "Самостійність асистента:" };
        foreach (var item in Items)
        {
            var mode = await settings.GetAsync(item.Kind, ct) switch
            {
                AutonomyMode.Ask => "ask — спершу питати",
                AutonomyMode.Off => "off — не змінювати",
                _ => "auto — робити (можна скасувати)"
            };
            lines.Add($"• {item.Name} ({item.Title}): {mode}");
        }

        lines.Add("Змінити: /set <дія> ask|auto|off");
        return string.Join('\n', lines);
    }
}
