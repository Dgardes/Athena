using Athena_Core.Core;

namespace Athena_Core.Modules.People;

public enum PeopleSort { Recent, Alphabet, Birthday }

/// <param name="Category">Name of the category.</param>
/// <param name="FoundIn">Where the search text was found when it was not the name.</param>
/// <param name="Today">Today's event the person takes part in.</param>
public sealed record PersonMatch(Person Person, string Category, string? FoundIn, CalendarEvent? Today);

/// <summary>The categories, search and order of the people screen.</summary>
public static class PeopleBrowser
{
    // "дружина" (wife) starts like "друж-" (friendship), so family is looked at first.
    private static readonly (string CategoryId, string[] Stems)[] RelationStems =
    [
        (PersonCategory.Family, ["мам", "мати", "тат", "батьк", "брат", "сестр", "дружин", "чоловік", "син", "доньк", "бабус", "дідус", "родич", "тітк", "дядьк"]),
        (PersonCategory.Friends, ["друг", "друж", "подруг", "приятел"]),
        (PersonCategory.Colleagues, ["колег", "співробітни"]),
        (PersonCategory.Clients, ["замовни", "клієнт"]),
        (PersonCategory.Study, ["одногрупни", "однокурсни", "керівни", "викладач"])
    ];

    /// <summary>The chosen category, otherwise the one suggested by the relation to the user.</summary>
    /// <param name="categories">The user's list; null means the default one.</param>
    public static string CategoryOf(Person person, IReadOnlyList<PersonCategory>? categories = null)
    {
        categories ??= PersonCategory.Defaults;
        if (categories.Any(c => c.Name == person.Category))
            return person.Category!;

        foreach (var relation in person.Relations.Where(r => r.PersonId == Relation.User))
        {
            var type = relation.Type.ToLowerInvariant();
            var stems = RelationStems.FirstOrDefault(
                c => c.Stems.Any(s => type.StartsWith(s, StringComparison.Ordinal)));
            if (categories.FirstOrDefault(c => c.Id == stems.CategoryId) is { } found)
                return found.Name;
        }

        return categories.FirstOrDefault(c => c.Id == PersonCategory.Others)?.Name ?? "Інші";
    }

    /// <summary>
    /// People of the category (null for all) matching the text. Those who take part in
    /// today's events come first whatever the order chosen.
    /// </summary>
    public static IReadOnlyList<PersonMatch> Browse(
        IReadOnlyList<Person> people,
        IReadOnlyList<CalendarEvent> events,
        DateTime now,
        string? search = null,
        string? category = null,
        PeopleSort sort = PeopleSort.Alphabet,
        IReadOnlyList<PersonCategory>? categories = null)
    {
        var today = events
            .Where(e => e.Start < now.Date.AddDays(1) && e.End > now.Date)
            .OrderBy(e => e.Start)
            .ToList();
        var text = search?.Trim() ?? "";

        var matches = new List<PersonMatch>();
        foreach (var person in people)
        {
            var own = CategoryOf(person, categories);
            if (category is not null && own != category)
                continue;
            if (!Matches(person, text, out var foundIn))
                continue;

            matches.Add(new PersonMatch(person, own, foundIn, today.FirstOrDefault(e => TakesPart(person, e))));
        }

        var alphabet = StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("uk-UA"), ignoreCase: true);
        var ordered = matches.OrderBy(m => m.Today is null);
        ordered = sort switch
        {
            PeopleSort.Recent => ordered.ThenByDescending(m => LastTouched(m.Person, events, now)),
            PeopleSort.Birthday => ordered.ThenBy(m => DaysToBirthday(m.Person, now.Date)),
            _ => ordered
        };
        return ordered.ThenBy(m => m.Person.Name, alphabet).ToList();
    }

    /// <summary>
    /// People whose name or nickname contains the typed text, those whose words start with it
    /// first, without the ones already chosen.
    /// </summary>
    public static IReadOnlyList<Person> Suggest(
        IReadOnlyList<Person> people, string? text, IReadOnlyCollection<string> chosen, int limit)
    {
        var typed = text?.Trim() ?? "";
        if (typed.Length == 0)
            return [];

        bool StartsWord(string? value) => value is not null
            && value.Split(' ').Any(word => word.StartsWith(typed, StringComparison.OrdinalIgnoreCase));

        return people
            .Where(p => Contains(p.Name, typed) || Contains(p.Nickname, typed))
            .Where(p => !chosen.Any(c => c.Equals(p.Name, StringComparison.OrdinalIgnoreCase)
                || c.Equals(p.Nickname, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(p => StartsWord(p.Name) || StartsWord(p.Nickname))
            .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(limit)
            .ToList();
    }

    public static bool TakesPart(Person person, CalendarEvent calendarEvent) =>
        calendarEvent.Participants.Any(p =>
            p.Equals(person.Name, StringComparison.OrdinalIgnoreCase)
            || (person.Nickname is not null && p.Equals(person.Nickname, StringComparison.OrdinalIgnoreCase)));

    /// <summary>People without a birthday go last.</summary>
    public static int DaysToBirthday(Person person, DateTime today)
    {
        if (person.Birthday is not { } birthday)
            return int.MaxValue;

        DateTime In(int year) => new(year, birthday.Month, Math.Min(birthday.Day, DateTime.DaysInMonth(year, birthday.Month)));
        var next = In(today.Year);
        if (next < today)
            next = In(today.Year + 1);
        return (next - today).Days;
    }

    /// <summary>The latest of the card's change and a past meeting.</summary>
    private static DateTime LastTouched(Person person, IReadOnlyList<CalendarEvent> events, DateTime now)
    {
        var met = events.Where(e => e.Start <= now && TakesPart(person, e)).Select(e => e.Start).DefaultIfEmpty().Max();
        var changed = person.UpdatedAt?.LocalDateTime ?? default;
        return met > changed ? met : changed;
    }

    private static bool Matches(Person person, string text, out string? foundIn)
    {
        foundIn = null;
        if (text.Length == 0
            || Contains(person.Name, text)
            || Contains(person.Nickname, text))
            return true;

        if (Contains(person.Email, text))
            foundIn = $"пошта: {person.Email}";
        else if (Contains(person.Telegram?.TrimStart('@'), text.TrimStart('@')))
            foundIn = $"telegram: {person.Telegram}";
        else if (SamePhone(person.Phone, text))
            foundIn = $"телефон: {person.Phone}";

        return foundIn is not null;
    }

    private static bool Contains(string? value, string text) =>
        value is not null && text.Length > 0 && value.Contains(text, StringComparison.OrdinalIgnoreCase);

    /// <summary>Phones are compared by digits, so spaces and dashes do not matter.</summary>
    private static bool SamePhone(string? phone, string text)
    {
        if (phone is null || text.Any(c => !char.IsDigit(c) && !"+-() ".Contains(c)))
            return false;

        var wanted = new string(text.Where(char.IsDigit).ToArray());
        return wanted.Length >= 3 && new string(phone.Where(char.IsDigit).ToArray()).Contains(wanted);
    }
}
