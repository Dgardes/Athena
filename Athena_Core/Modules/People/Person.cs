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

    /// <summary>Group chosen by the user; null means "judge by the relation".</summary>
    public string? Category { get; init; }

    /// <summary>When the card was last changed by the user or the assistant.</summary>
    public DateTimeOffset? UpdatedAt { get; init; }
}

/// <summary>Manual changes to the People Graph; they go through the same module as the assistant's.</summary>
public interface IPeopleEditor
{
    /// <summary>Adds the person (empty id) or replaces the card.</summary>
    /// <returns>Null when saved, otherwise what is wrong.</returns>
    Task<string?> SavePersonAsync(Person person, CancellationToken ct = default);

    /// <summary>Also removes other people's relations to this person.</summary>
    Task DeletePersonAsync(string id, CancellationToken ct = default);
}

/// <summary>Read access to the People Graph for clients (lists in the UI).</summary>
public interface IPeopleDirectory
{
    /// <summary>Everyone except the user.</summary>
    Task<IReadOnlyList<Person>> GetAllAsync(CancellationToken ct = default);

    /// <summary>The user's own profile (id <see cref="Relation.User"/>); empty until something is learned.</summary>
    Task<Person> GetProfileAsync(CancellationToken ct = default);
}
