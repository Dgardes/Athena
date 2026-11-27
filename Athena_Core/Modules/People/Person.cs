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

    /// <summary>Regular habits and schedule; used for the user's own profile.</summary>
    public List<string> Routine { get; init; } = [];

    public List<Relation> Relations { get; init; } = [];
}

/// <summary>Read access to the People Graph for clients (lists in the UI).</summary>
public interface IPeopleDirectory
{
    /// <summary>Everyone except the user.</summary>
    Task<IReadOnlyList<Person>> GetAllAsync(CancellationToken ct = default);

    /// <summary>The user's own profile (id <see cref="Relation.User"/>); empty until something is learned.</summary>
    Task<Person> GetProfileAsync(CancellationToken ct = default);
}
