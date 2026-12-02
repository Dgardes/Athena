using System.Globalization;
using System.Text.Json.Nodes;
using Athena_Core.Core;
using static Athena_Core.Modules.ToolSupport;

namespace Athena_Core.Modules.People;

/// <summary>People Graph: long-term memory about people and past interactions.</summary>
public sealed class PeopleModule(
    IStorageProvider storage, ICalendarProvider calendar, TimeProvider clock, IUserContext userContext)
    : IChangingModule, IMemoryModule, IMemoryService, IPeopleDirectory, IPeopleEditor, IPromptSection
{
    private const string PeoplePrefix = "people/";
    private const string EpisodePrefix = "episodes/";
    private const int MaxEpisodes = 5;
    private const int MaxUpcomingEvents = 20;
    private const int UpcomingDays = 14;
    private const int BirthdayDays = 7;

    private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("uk-UA");

    /// <summary>An episode together with the people it mentions.</summary>
    private sealed record StoredEpisode(DateTimeOffset Timestamp, string UserText, string AssistantText, List<string> PersonIds);

    public string Id => ModuleIds.People;

    public string Name => "People Graph";

    public IReadOnlyList<ToolDefinition> GetTools() =>
    [
        Tool("find_person",
            "Знайти людину в People Graph за ім'ям, прізвиськом, типом зв'язку або вподобанням.",
            ("query", Text("Ім'я, прізвисько, тип зв'язку (замовник, колега, друг) або ключове слово"), true))
            with { Label = "пошук людини" },
        Tool("list_people",
            "Усі люди в базі: їх кількість, імена та зв'язки. Для запитань про всю базу (скільки людей, хто там є).")
            with { Label = "читання списку людей" },
        Tool("save_person",
            "Додати нову людину або оновити дані наявної.",
            ("name", Text("Ім'я та прізвище"), true),
            ("nickname", Text("Як користувач називає цю людину"), false),
            ("phone", Text("Телефон"), false),
            ("email", Text("Електронна пошта"), false),
            ("telegram", Text("Telegram"), false),
            ("birthday", Text("День народження, yyyy-MM-dd"), false),
            ("relation", Text("Ким доводиться користувачу: друг, колега, замовник тощо"), false),
            ("notes", Text("Нотатки"), false))
            with { Label = "збереження людини" },
        Tool("add_person_fact",
            "Запам'ятати новий факт або вподобання про вже відому людину.",
            ("name", Text("Ім'я людини"), true),
            ("fact", Text("Факт або вподобання"), true))
            with { Label = "запис факту про людину" },
        Tool("save_user_fact",
            "Запам'ятати факт про самого користувача (не про інших людей) у його профілі.",
            ("kind", Text("name — як звати користувача; work — робота; hobby — хобі; schedule — звичний розклад " +
                "чи звичка; preference — вподобання; other — інше"), true),
            ("text", Text("Ім'я або факт, коротко"), true))
            with { Label = "запис у ваш профіль" },
        Tool("get_user_context",
            "Усі факти, відомі про самого користувача. Потрібен, коли стислого профілю в системному повідомленні замало.")
            with { Label = "читання вашого профілю" }
    ];

    public async Task<string?> BuildAsync(string query, CancellationToken ct = default)
    {
        var lines = new List<string>();
        if (!await userContext.IsCollectingAsync(ct))
            lines.Add("Збирання контексту користувача вимкнено: не викликай save_user_fact.");

        var today = clock.GetLocalNow().DateTime.Date;
        var people = await GetAllAsync(ct);
        // A request about certain people hears only about their birthdays: the model once gave
        // another person's coming birthday to the person the user asked about.
        var tokens = TextMatching.Tokenize(query);
        var named = people.Where(p => IsMentioned(p, tokens)).ToList();
        var birthdays = (named.Count > 0 ? named : people)
            .Select(p => (p.Name, Days: PeopleBrowser.DaysToBirthday(p, today)))
            .Where(p => p.Days <= BirthdayDays)
            .OrderBy(p => p.Days)
            .Select(p => $"{p.Name} — {today.AddDays(p.Days).ToString("d MMMM", Culture)}")
            .ToList();
        // Kept apart from the people of the request and tied to names explicitly: the model once
        // gave the birthday of the only person listed here to the person the user asked about.
        if (birthdays.Count > 0)
            lines.Add($"Дні народження в найближчі {BirthdayDays} днів (лише в цих людей, ні в кого іншого): " +
                $"{string.Join("; ", birthdays)}. Не приписуй цю дату іншій людині.");

        return lines.Count == 0 ? null : string.Join('\n', lines);
    }

    public Task<ModuleResult> ExecuteAsync(string toolName, JsonObject parameters, IModuleContext ctx, CancellationToken ct = default) =>
        toolName switch
        {
            "find_person" => FindPersonAsync(parameters, ct),
            "list_people" => ListPeopleAsync(ct),
            "save_person" => SavePersonAsync(parameters, ct),
            "add_person_fact" => AddFactAsync(parameters, ct),
            "save_user_fact" => SaveUserFactAsync(parameters, ct),
            "get_user_context" => GetUserContextAsync(ct),
            _ => Task.FromResult(ModuleResult.Fail($"Невідомий інструмент: {toolName}"))
        };

    public ActionKind? GetActionKind(string toolName) =>
        toolName is "save_person" or "add_person_fact" or "save_user_fact" ? ActionKind.SavePerson : null;

    public async Task<ModuleResult> DescribeAsync(
        string toolName, JsonObject parameters, IReadOnlyList<PendingAction> earlier, CancellationToken ct = default)
    {
        if (toolName == "save_user_fact")
        {
            var (module, text) = UserFactArguments(parameters);
            if (!await userContext.IsCollectingAsync(ct))
                return ModuleResult.Fail(CollectionOff);
            return ModuleResult.Ok(module is null ? $"ваше ім'я: {text}" : $"ваш профіль, «{module}»: {text}");
        }

        var name = parameters.RequiredString("name");
        if (toolName == "add_person_fact")
        {
            var fact = parameters.RequiredString("fact");
            var matches = await FindByNameAsync(name, ct);
            var proposedNow = matches.Count == 0 && earlier.Any(a => a.ToolName == "save_person"
                && string.Equals(a.Arguments.OptionalString("name"), name, StringComparison.OrdinalIgnoreCase));
            // An unknown person may still be added by another change of the same request.
            if (matches.Count != 1 && !proposedNow)
                return matches.Count == 0
                    ? ModuleResult.FailBlocked(NotUnique(name, 0))
                    : ModuleResult.Fail(NotUnique(name, matches.Count));

            return ModuleResult.Ok($"новий факт про «{(proposedNow ? name : matches[0].Name)}»: {fact}");
        }

        var birthday = ParseBirthday(parameters);
        var existing = await FindExactAsync(name, ct);
        var fields = new (string Label, string? Value)[]
        {
            ("прізвисько", parameters.OptionalString("nickname")),
            ("телефон", parameters.OptionalString("phone")),
            ("пошта", parameters.OptionalString("email")),
            ("telegram", parameters.OptionalString("telegram")),
            ("день народження", birthday?.ToString("d MMMM yyyy", Culture)),
            ("зв'язок", parameters.OptionalString("relation")),
            ("нотатки", parameters.OptionalString("notes"))
        };
        var details = string.Join("; ", fields.Where(f => f.Value is not null).Select(f => $"{f.Label}: {f.Value}"));
        var title = existing is null ? $"нова людина «{name}»" : $"зміни для «{existing.Name}»";
        return ModuleResult.Ok(details.Length > 0 ? $"{title} — {details}" : title);
    }

    public Task<IReadOnlyList<Person>> GetAllAsync(CancellationToken ct = default) =>
        storage.QueryAsync<Person>(PeoplePrefix, p => p.Id != Relation.User, ct);

    private const string CollectionOff = "Збирання контексту користувача вимкнено в налаштуваннях.";

    /// <summary>Only the summaries of the modules the request needs, to spend fewer tokens.</summary>
    private static List<string> DescribeUser(UserContext context, string query)
    {
        var lines = new List<string>();
        if (context.Name.Length > 0)
            lines.Add($"ім'я: {context.Name}");

        var relevant = ContextModules.Relevant(query, context);
        lines.AddRange(relevant
            .Where(context.Summaries.ContainsKey)
            .Select(module => $"{module}: {context.Summaries[module]}"));

        var omitted = context.Summaries.Keys.Where(m => !relevant.Contains(m)).ToList();
        if (omitted.Count > 0)
            lines.Add($"є ще відомості ({string.Join(", ", omitted)}) — інструмент get_user_context");
        return lines;
    }

    /// <summary>A null module means the user's name.</summary>
    private static (string? Module, string Text) UserFactArguments(JsonObject args)
    {
        var kind = args.RequiredString("kind").ToLowerInvariant();
        var module = kind switch
        {
            "name" => null,
            "work" => ContextModules.Work,
            "hobby" => ContextModules.Hobby,
            "schedule" or "routine" => ContextModules.Schedule,
            "preference" => ContextModules.Preferences,
            "other" => ContextModules.Other,
            _ => throw new ArgumentException(
                $"Невідомий вид факту: {kind}. Можливі: name, work, hobby, schedule, preference, other.")
        };
        return (module, args.RequiredString("text"));
    }

    private async Task<ModuleResult> SaveUserFactAsync(JsonObject args, CancellationToken ct)
    {
        var (module, text) = UserFactArguments(args);
        if (!await userContext.IsCollectingAsync(ct))
            return ModuleResult.Fail(CollectionOff);

        if (module is null)
            await userContext.SetNameAsync(text, ct);
        else if (!await userContext.AddAsync(module, text, ct))
            return ModuleResult.Ok("Це вже є в профілі.");

        return ModuleResult.Ok($"Записано в профіль: {text}");
    }

    private async Task<ModuleResult> GetUserContextAsync(CancellationToken ct)
    {
        var context = await userContext.GetAsync(ct);
        return context.IsEmpty
            ? ModuleResult.Ok("Про користувача ще нічого не відомо.")
            : Result(new
            {
                name = context.Name,
                facts = context.Facts.Select(f => new { module = f.Module, text = f.Text })
            });
    }

    public Task SaveAsync(Person person, CancellationToken ct = default) =>
        storage.SetAsync(PeoplePrefix + person.Id, person, ct);

    public async Task<string?> SavePersonAsync(Person person, CancellationToken ct = default)
    {
        var name = person.Name.Trim();
        if (name.Length == 0)
            return "Вкажіть ім'я.";
        if ((await FindExactAsync(name, ct)) is { } other && other.Id != person.Id)
            return $"Людина «{other.Name}» уже є в списку.";

        var id = person.Id.Length > 0 ? person.Id : NewId();
        await SaveAsync(person with { Id = id, Name = name, UpdatedAt = clock.GetLocalNow() }, ct);
        return null;
    }

    public async Task DeletePersonAsync(string id, CancellationToken ct = default)
    {
        await storage.DeleteAsync(PeoplePrefix + id, ct);
        foreach (var person in await GetAllAsync(ct))
        {
            if (person.Relations.RemoveAll(r => r.PersonId == id) > 0)
                await SaveAsync(person, ct);
        }
    }

    /// <summary>Matches by name and relation first; keywords are used only when nobody was named.</summary>
    public async Task<IReadOnlyList<Person>> SearchAsync(string query, CancellationToken ct = default)
    {
        var people = await GetAllAsync(ct);
        var tokens = TextMatching.Tokenize(query);

        var named = people.Where(p => IsMentioned(p, tokens)).ToList();
        if (named.Count > 0)
            return named;

        var related = people.Where(p => p.Relations.Any(r => TextMatching.MentionsName(tokens, r.Type))).ToList();
        if (related.Count > 0)
            return related;

        var keywords = TextMatching.Keywords(query);
        return people.Where(p => TextMatching.ContainsAnyKeyword(Describe(p), keywords)).ToList();
    }

    public async Task<MemorySnapshot> GetRelevantContextAsync(string query, CancellationToken ct = default)
    {
        var people = await SearchAsync(query, ct);
        var ids = people.Select(p => p.Id).ToHashSet();
        var keywords = TextMatching.Keywords(query);

        var episodes = await storage.QueryAsync<StoredEpisode>(
            EpisodePrefix,
            e => e.PersonIds.Any(ids.Contains) || TextMatching.ContainsAnyKeyword(e.UserText, keywords),
            ct);

        var now = clock.GetLocalNow().DateTime;
        var events = await calendar.GetAsync(now, now.Date.AddDays(UpcomingDays), ct);

        return new MemorySnapshot(
            people.Select(Describe).ToList(),
            episodes.OrderBy(e => e.Timestamp).TakeLast(MaxEpisodes)
                .Select(e => $"{e.Timestamp:yyyy-MM-dd}: {e.UserText} → {e.AssistantText}")
                .ToList(),
            events.Take(MaxUpcomingEvents)
                .Select(e => $"{e.Start.ToString("yyyy-MM-dd ddd HH:mm", Culture)}–{e.End:HH:mm} {e.Title}")
                .ToList())
        {
            // The user is relevant to every request; which parts of the context are, depends on it.
            Profile = DescribeUser(await userContext.GetAsync(ct), query)
        };
    }

    public async Task StoreEpisodeAsync(Episode episode, CancellationToken ct = default)
    {
        var tokens = TextMatching.Tokenize(episode.UserText);
        var mentioned = (await GetAllAsync(ct)).Where(p => IsMentioned(p, tokens)).Select(p => p.Id).ToList();

        var key = $"{EpisodePrefix}{episode.Timestamp.UtcTicks:D19}-{NewId()}";
        await storage.SetAsync(key, new StoredEpisode(episode.Timestamp, episode.UserText, episode.AssistantText, mentioned), ct);
    }

    private static bool IsMentioned(Person person, IReadOnlyList<string> tokens) =>
        TextMatching.MentionsName(tokens, person.Name)
        || (person.Nickname is not null && TextMatching.MentionsName(tokens, person.Nickname));

    private static string Describe(Person person)
    {
        var parts = new List<string>
        {
            person.Nickname is null ? person.Name : $"{person.Name} («{person.Nickname}»)"
        };
        if (person.Relations.Count > 0)
            parts.Add("зв'язок: " + string.Join(", ", person.Relations.Select(r => r.Since is null ? r.Type : $"{r.Type} з {r.Since:yyyy-MM-dd}")));
        if (person.Preferences.Count > 0)
            parts.Add("вподобання: " + string.Join("; ", person.Preferences));
        if (person.Birthday is { } birthday)
            parts.Add($"день народження: {birthday.ToString("d MMMM yyyy", Culture)}");
        if (person.Phone is not null)
            parts.Add($"телефон: {person.Phone}");
        if (person.Email is not null)
            parts.Add($"пошта: {person.Email}");
        if (person.Telegram is not null)
            parts.Add($"telegram: {person.Telegram}");
        if (person.Notes is not null)
            parts.Add($"нотатки: {person.Notes}");
        return string.Join(" | ", parts);
    }

    private async Task<ModuleResult> FindPersonAsync(JsonObject args, CancellationToken ct)
    {
        var query = args.RequiredString("query");
        var found = await SearchAsync(query, ct);
        if (found.Count > 0)
            return Result(found);

        // An empty search is an answer, not an error, and says nothing about the size of the base.
        var total = (await GetAllAsync(ct)).Count;
        return Result(new
        {
            found,
            totalPeople = total,
            note = $"За запитом «{query}» нікого не знайдено. Усього людей у базі: {total}; повний перелік дає list_people."
        });
    }

    private async Task<ModuleResult> ListPeopleAsync(CancellationToken ct)
    {
        var people = await GetAllAsync(ct);
        return Result(new
        {
            count = people.Count,
            people = people.OrderBy(p => p.Name, StringComparer.Create(Culture, ignoreCase: true))
                .Select(p => new { name = p.Name, nickname = p.Nickname, relations = p.Relations.Select(r => r.Type) })
        });
    }

    private async Task<ModuleResult> SavePersonAsync(JsonObject args, CancellationToken ct)
    {
        var name = args.RequiredString("name");
        var person = await FindExactAsync(name, ct) ?? new Person(NewId(), name);
        var birthday = ParseBirthday(args);

        person = person with
        {
            Nickname = args.OptionalString("nickname") ?? person.Nickname,
            Phone = args.OptionalString("phone") ?? person.Phone,
            Email = args.OptionalString("email") ?? person.Email,
            Telegram = args.OptionalString("telegram") ?? person.Telegram,
            Birthday = birthday ?? person.Birthday,
            Notes = args.OptionalString("notes") ?? person.Notes
        };

        if (args.OptionalString("relation") is { } relation && !person.Relations.Any(r => r.Type == relation))
            person.Relations.Add(new Relation(Relation.User, relation, DateOnly.FromDateTime(clock.GetLocalNow().DateTime)));

        person = person with { UpdatedAt = clock.GetLocalNow() };
        await SaveAsync(person, ct);
        return Result(person);
    }

    private async Task<Person?> FindExactAsync(string name, CancellationToken ct) =>
        (await GetAllAsync(ct)).FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    private async Task<List<Person>> FindByNameAsync(string name, CancellationToken ct)
    {
        var tokens = TextMatching.Tokenize(name);
        return (await GetAllAsync(ct)).Where(p => IsMentioned(p, tokens)).ToList();
    }

    private static string NotUnique(string name, int matches) =>
        matches == 0 ? $"Людину «{name}» не знайдено." : $"Ім'я «{name}» неоднозначне.";

    private static DateOnly? ParseBirthday(JsonObject args)
    {
        if (args.OptionalString("birthday") is not { } text)
            return null;

        return DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : throw new ArgumentException($"Некоректна дата народження: {text}. Формат: yyyy-MM-dd.");
    }

    private async Task<ModuleResult> AddFactAsync(JsonObject args, CancellationToken ct)
    {
        var name = args.RequiredString("name");
        var fact = args.RequiredString("fact");
        var matches = await FindByNameAsync(name, ct);
        if (matches.Count != 1)
            return matches.Count == 0
                ? ModuleResult.FailBlocked(NotUnique(name, 0))
                : ModuleResult.Fail(NotUnique(name, matches.Count));

        var person = matches[0] with { UpdatedAt = clock.GetLocalNow() };
        person.Preferences.Add(fact);
        await SaveAsync(person, ct);
        return Result(person);
    }
}
