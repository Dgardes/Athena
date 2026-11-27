using Athena_Core.Core;
using static Athena_Core.Modules.ToolSupport;

namespace Athena_Core.Modules.Calendar;

/// <param name="Color">"#RRGGBB".</param>
public sealed record EventCategory(string Id, string Name, string Color);

public interface ICategoryStore
{
    Task<IReadOnlyList<EventCategory>> GetAllAsync(CancellationToken ct = default);

    /// <summary>Adds the category (empty id) or replaces it.</summary>
    /// <returns>Null when saved, otherwise what is wrong.</returns>
    Task<string?> SaveAsync(EventCategory category, CancellationToken ct = default);

    /// <summary>Events of a deleted category stay, without a category.</summary>
    Task DeleteAsync(string id, CancellationToken ct = default);

    /// <summary>Creates the starting categories, once per database.</summary>
    Task EnsureDefaultsAsync(CancellationToken ct = default);
}

public sealed class CategoryStore(IStorageProvider storage) : ICategoryStore
{
    private const string Prefix = "categories/";
    private const string MarkerKey = "meta/categories";

    public static IReadOnlyList<EventCategory> Defaults { get; } =
    [
        new("cat-work", "Робота", "#7FAEF5"),
        new("cat-meeting", "Зустріч", "#F2A766"),
        new("cat-hobby", "Хобі", "#C3A1EE"),
        new("cat-study", "Навчання", "#4FCBBE")
    ];

    public async Task<IReadOnlyList<EventCategory>> GetAllAsync(CancellationToken ct = default) =>
        (await storage.QueryAsync<EventCategory>(Prefix, ct: ct))
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    public async Task<string?> SaveAsync(EventCategory category, CancellationToken ct = default)
    {
        var name = category.Name.Trim();
        if (name.Length == 0)
            return "Вкажіть назву категорії.";
        if (!IsColor(category.Color))
            return "Колір задається як #RRGGBB, наприклад #3D7BE0.";
        if ((await GetAllAsync(ct)).Any(c => c.Id != category.Id && c.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            return $"Категорія «{name}» вже є.";

        var id = category.Id.Length > 0 ? category.Id : NewId();
        await storage.SetAsync(Prefix + id, category with { Id = id, Name = name }, ct);
        return null;
    }

    public Task DeleteAsync(string id, CancellationToken ct = default) => storage.DeleteAsync(Prefix + id, ct);

    public async Task EnsureDefaultsAsync(CancellationToken ct = default)
    {
        if (await storage.GetAsync<bool>(MarkerKey, ct))
            return;

        foreach (var category in Defaults)
            await storage.SetAsync(Prefix + category.Id, category, ct);
        await storage.SetAsync(MarkerKey, true, ct);
    }

    private static bool IsColor(string text) =>
        text.Length == 7 && text[0] == '#' && text.Skip(1).All(Uri.IsHexDigit);
}
