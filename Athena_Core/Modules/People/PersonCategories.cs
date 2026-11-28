using Athena_Core.Core;
using static Athena_Core.Modules.ToolSupport;

namespace Athena_Core.Modules.People;

/// <param name="Id">Stable: the automatic grouping by relation refers to the default ids.</param>
/// <param name="Color">"#RRGGBB".</param>
public sealed record PersonCategory(string Id, string Name, string Color)
{
    public const string Friends = "pc-friends";
    public const string Colleagues = "pc-colleagues";
    public const string Clients = "pc-clients";
    public const string Family = "pc-family";
    public const string Study = "pc-study";

    /// <summary>Takes everyone no other category fits, so it cannot be deleted.</summary>
    public const string Others = "pc-others";

    public static IReadOnlyList<PersonCategory> Defaults { get; } =
    [
        new(Friends, "Друзі", "#8FD174"),
        new(Colleagues, "Колеги", "#7FAEF5"),
        new(Clients, "Замовники", "#E8CC5A"),
        new(Family, "Родина", "#F08C9B"),
        new(Study, "Навчання", "#4FCBBE"),
        new(Others, "Інші", "#B8C2CC")
    ];
}

public interface IPersonCategoryStore
{
    Task<IReadOnlyList<PersonCategory>> GetAllAsync(CancellationToken ct = default);

    /// <summary>Adds the category (empty id) or replaces it; a new name follows the people in it.</summary>
    /// <returns>Null when saved, otherwise what is wrong.</returns>
    Task<string?> SaveAsync(PersonCategory category, CancellationToken ct = default);

    /// <summary>People of a deleted category are grouped by their relation again.</summary>
    Task<string?> DeleteAsync(string id, CancellationToken ct = default);
}

/// <summary>A person's card refers to a category by name, as it did while the list was fixed.</summary>
public sealed class PersonCategoryStore(IStorageProvider storage) : IPersonCategoryStore
{
    private const string Key = "settings/person-categories";
    private const string PeoplePrefix = "people/";

    public async Task<IReadOnlyList<PersonCategory>> GetAllAsync(CancellationToken ct = default) =>
        await LoadAsync(ct);

    public async Task<string?> SaveAsync(PersonCategory category, CancellationToken ct = default)
    {
        var name = category.Name.Trim();
        if (name.Length == 0)
            return "Вкажіть назву категорії.";
        if (category.Color.Length != 7 || category.Color[0] != '#' || !category.Color.Skip(1).All(Uri.IsHexDigit))
            return "Колір задається як #RRGGBB, наприклад #3D7BE0.";

        var all = await LoadAsync(ct);
        if (all.Any(c => c.Id != category.Id && c.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            return $"Категорія «{name}» вже є.";

        var index = all.FindIndex(c => c.Id == category.Id);
        if (index < 0)
        {
            // New ones go before "Інші", which stays last.
            var others = all.FindIndex(c => c.Id == PersonCategory.Others);
            all.Insert(others < 0 ? all.Count : others, category with { Id = NewId(), Name = name });
        }
        else
        {
            var old = all[index].Name;
            all[index] = category with { Name = name };
            if (old != name)
                await MovePeopleAsync(old, name, ct);
        }

        await storage.SetAsync(Key, all, ct);
        return null;
    }

    public async Task<string?> DeleteAsync(string id, CancellationToken ct = default)
    {
        if (id == PersonCategory.Others)
            return "Цю категорію видалити не можна: у ній ті, кому не підходить жодна інша.";

        var all = await LoadAsync(ct);
        if (all.FirstOrDefault(c => c.Id == id) is not { } found)
            return null;

        all.Remove(found);
        await MovePeopleAsync(found.Name, null, ct);
        await storage.SetAsync(Key, all, ct);
        return null;
    }

    private async Task<List<PersonCategory>> LoadAsync(CancellationToken ct) =>
        await storage.GetAsync<List<PersonCategory>>(Key, ct) ?? [.. PersonCategory.Defaults];

    private async Task MovePeopleAsync(string from, string? to, CancellationToken ct)
    {
        foreach (var person in await storage.QueryAsync<Person>(PeoplePrefix, p => p.Category == from, ct))
            await storage.SetAsync(PeoplePrefix + person.Id, person with { Category = to }, ct);
    }
}
