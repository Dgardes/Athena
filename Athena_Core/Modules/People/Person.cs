namespace Athena_Core.Modules.People;

/// <param name="PersonId">Whom the relation is with; <see cref="Relation.User"/> means the owner of the assistant.</param>
public sealed record Relation(string PersonId, string Type, DateOnly? Since = null)
{
    public const string User = "user";
}

public sealed record Person(
    string Id,
    string Name,
    string? Nickname = null,
    string? Phone = null,
    string? Email = null,
    string? Telegram = null,
    DateOnly? Birthday = null,
    string? Notes = null)
{
    public List<string> Preferences { get; init; } = [];

    public List<Relation> Relations { get; init; } = [];
}

/// <summary>Read access to the People Graph for clients (lists in the UI).</summary>
public interface IPeopleDirectory
{
    Task<IReadOnlyList<Person>> GetAllAsync(CancellationToken ct = default);
}
