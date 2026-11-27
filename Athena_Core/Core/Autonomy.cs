namespace Athena_Core.Core;

/// <summary>Kinds of changes the assistant can make, each with its own autonomy setting.</summary>
public enum ActionKind { SavePerson, CreateEvent, MoveEvent, DeleteEvent, Reminder }

public enum AutonomyMode
{
    /// <summary>Show what would change and wait for the user's "yes".</summary>
    Ask,

    /// <summary>Do it at once; the user can undo it afterwards.</summary>
    Auto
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
                AutonomyMode? mode = value switch { "ask" => AutonomyMode.Ask, "auto" => AutonomyMode.Auto, _ => null };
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
        $"Формат: /set <дія> ask|auto. Дії: {string.Join(", ", Items.Select(i => i.Name))}.";

    private async Task<string> ListAsync(CancellationToken ct)
    {
        var lines = new List<string> { "Самостійність асистента:" };
        foreach (var item in Items)
        {
            var mode = await settings.GetAsync(item.Kind, ct) == AutonomyMode.Ask ? "ask — спершу питати" : "auto — робити (можна скасувати)";
            lines.Add($"• {item.Name} ({item.Title}): {mode}");
        }

        lines.Add("Змінити: /set <дія> ask|auto");
        return string.Join('\n', lines);
    }
}
