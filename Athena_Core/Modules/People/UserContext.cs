using Athena_Core.Core;
using static Athena_Core.Modules.ToolSupport;

namespace Athena_Core.Modules.People;

public sealed record UserFact(string Id, string Module, string Text, DateTimeOffset AddedAt);

/// <summary>
/// Everything collected about the user: all facts, and separately a short summary of each
/// logical module, rebuilt when the facts of that module change.
/// </summary>
public sealed record UserContext(string Name, List<UserFact> Facts, Dictionary<string, string> Summaries)
{
    public static UserContext Empty => new("", [], []);

    public bool IsEmpty => Name.Length == 0 && Facts.Count == 0;
}

public static class ContextModules
{
    public const string Work = "Робота";
    public const string Hobby = "Хобі";
    public const string Schedule = "Розклад";
    public const string Preferences = "Вподобання";
    public const string Other = "Інше";

    public static IReadOnlyList<string> All { get; } = [Work, Hobby, Schedule, Preferences, Other];

    /// <summary>Beginnings of words that make a module relevant to a request.</summary>
    private static readonly Dictionary<string, string[]> Triggers = new()
    {
        [Work] = ["робот", "прац", "замовник", "клієнт", "проєкт", "проект", "колег", "дедлайн", "офіс"],
        [Hobby] = ["хобі", "спорт", "футбол", "трен", "відпоч", "вихідн", "дозвіл", "книг", "фільм", "музик", "вільн"],
        [Schedule] =
        [
            "розклад", "план", "заплан", "признач", "зустр", "нагад", "коли", "час", "сьогодн", "завтра",
            "тиждень", "тижн", "тижд", "ранк", "вечор", "вільн", "поді", "перенес", "календар"
        ],
        // Meeting preferences matter when something is being scheduled.
        [Preferences] = ["вподоб", "любл", "улюблен", "подоба", "хочу", "порад", "подарун", "кав", "їж", "признач", "зустр", "заплан"],
        [Other] = []
    };

    private static readonly string[] AboutTheUser = ["про мене", "ти знаєш", "мій профіль", "про себе", "мої дані"];

    /// <summary>The modules whose summaries the request needs.</summary>
    public static IReadOnlyList<string> Relevant(string query, UserContext context)
    {
        var lower = query.ToLowerInvariant();
        if (AboutTheUser.Any(lower.Contains))
            return All;

        var tokens = TextMatching.Tokenize(query);
        var keywords = TextMatching.Keywords(query);
        return All
            .Where(module => Triggers[module].Any(t => tokens.Any(word => word.StartsWith(t, StringComparison.Ordinal)))
                || context.Facts.Any(f => f.Module == module && TextMatching.ContainsAnyKeyword(f.Text, keywords)))
            .ToList();
    }
}

/// <summary>The user's own context, kept apart from the People Graph.</summary>
public interface IUserContext
{
    Task<UserContext> GetAsync(CancellationToken ct = default);

    /// <summary>Replaces the name and the facts (editing by the user).</summary>
    Task SaveAsync(string name, IReadOnlyList<(string Module, string Text)> facts, CancellationToken ct = default);

    /// <returns>False when the fact is already known.</returns>
    Task<bool> AddAsync(string module, string text, CancellationToken ct = default);

    Task SetNameAsync(string name, CancellationToken ct = default);

    /// <summary>Whether the assistant may record new facts.</summary>
    Task<bool> IsCollectingAsync(CancellationToken ct = default);

    Task SetCollectingAsync(bool collecting, CancellationToken ct = default);
}

public sealed class UserContextStore(IStorageProvider storage, TimeProvider clock) : IUserContext
{
    /// <summary>Longest summary of one module, in characters.</summary>
    public const int SummaryLength = 160;

    private const string Key = "context/user";
    private const string CollectKey = "settings/context-collection";
    private const string LegacyKey = "people/" + Relation.User;

    public async Task<UserContext> GetAsync(CancellationToken ct = default)
    {
        if (await storage.GetAsync<UserContext>(Key, ct) is { } stored)
            return stored;

        // A profile saved by the earlier version was a card in the People Graph.
        if (await storage.GetAsync<Person>(LegacyKey, ct) is not { } old)
            return UserContext.Empty;

        var facts = old.Routine.Select(t => Fact(ContextModules.Schedule, t))
            .Concat(old.Preferences.Select(t => Fact(ContextModules.Preferences, t)))
            .ToList();
        return Summarize(new UserContext(old.Name, facts, []));
    }

    public async Task SaveAsync(string name, IReadOnlyList<(string Module, string Text)> facts, CancellationToken ct = default)
    {
        var existing = (await GetAsync(ct)).Facts;
        var updated = facts
            .Select(f => (f.Module, Text: f.Text.Trim()))
            .Where(f => f.Text.Length > 0)
            .Distinct()
            // An unchanged fact keeps its date.
            .Select(f => existing.FirstOrDefault(e => e.Module == f.Module && e.Text == f.Text) ?? Fact(f.Module, f.Text))
            .ToList();
        await storage.SetAsync(Key, Summarize(new UserContext(name.Trim(), updated, [])), ct);
    }

    public async Task<bool> AddAsync(string module, string text, CancellationToken ct = default)
    {
        var context = await GetAsync(ct);
        if (context.Facts.Any(f => f.Text.Equals(text, StringComparison.OrdinalIgnoreCase)))
            return false;

        context.Facts.Add(Fact(module, text));
        await storage.SetAsync(Key, Summarize(context), ct);
        return true;
    }

    public async Task SetNameAsync(string name, CancellationToken ct = default) =>
        await storage.SetAsync(Key, (await GetAsync(ct)) with { Name = name.Trim() }, ct);

    public async Task<bool> IsCollectingAsync(CancellationToken ct = default) =>
        await storage.GetAsync<string>(CollectKey, ct) != "off";

    public Task SetCollectingAsync(bool collecting, CancellationToken ct = default) =>
        storage.SetAsync(CollectKey, collecting ? "on" : "off", ct);

    /// <summary>
    /// A summary is the newest facts of the module that fit in <see cref="SummaryLength"/>,
    /// plus the number of those left out. It needs no model call.
    /// </summary>
    private static UserContext Summarize(UserContext context)
    {
        var summaries = new Dictionary<string, string>();
        foreach (var module in ContextModules.All)
        {
            var facts = context.Facts.Where(f => f.Module == module).Reverse().Select(f => f.Text.TrimEnd('.', ';')).ToList();
            if (facts.Count == 0)
                continue;

            var taken = 1;
            var text = facts[0].Length > SummaryLength ? facts[0][..SummaryLength] + "…" : facts[0];
            while (taken < facts.Count && text.Length + 2 + facts[taken].Length <= SummaryLength)
                text += "; " + facts[taken++];
            summaries[module] = taken < facts.Count ? $"{text} (ще фактів: {facts.Count - taken})" : text;
        }

        return context with { Summaries = summaries };
    }

    private UserFact Fact(string module, string text) =>
        new(NewId(), ContextModules.All.Contains(module) ? module : ContextModules.Other, text, clock.GetLocalNow());
}
