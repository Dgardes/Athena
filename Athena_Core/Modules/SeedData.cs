using Athena_Core.Core;
using Athena_Core.Modules.Calendar;
using Athena_Core.Modules.People;

namespace Athena_Core.Modules;

/// <summary>Test data for the demo and the experiment; calendar dates are relative to the current week.</summary>
public sealed class SeedData(IStorageProvider storage, ICalendarProvider calendar, TimeProvider clock, ICategoryStore categories)
{
    internal const string MarkerKey = "meta/seeded";
    internal const string CategorizedKey = "meta/seed-categories";

    public async Task EnsureSeededAsync(CancellationToken ct = default)
    {
        // Also for databases seeded before categories existed.
        await categories.EnsureDefaultsAsync(ct);
        if (await storage.GetAsync<bool>(MarkerKey, ct))
        {
            await CategorizeAsync(ct);
            return;
        }

        var now = clock.GetLocalNow();
        var monday = now.Date.AddDays(-(((int)now.DayOfWeek + 6) % 7));

        // The marker doubles as protection against seeding the same database twice.
        var people = new PeopleModule(storage, calendar, clock, new UserContextStore(storage, clock));
        foreach (var person in People())
            await people.SaveAsync(person, ct);

        var index = 0;
        foreach (var (day, from, to, title, participants) in Events())
        {
            await calendar.AddAsync(new CalendarEvent(
                $"seed{++index:D2}",
                title,
                monday.AddDays(day) + TimeSpan.Parse(from),
                monday.AddDays(day) + TimeSpan.Parse(to),
                participants)
            {
                CategoryId = CategoryOf(title)
            }, ct);
        }

        foreach (var (daysAgo, user, assistant) in Episodes())
            await people.StoreEpisodeAsync(new Episode(now.AddDays(-daysAgo), user, assistant), ct);

        await storage.SetAsync(MarkerKey, true, ct);
        await storage.SetAsync(CategorizedKey, true, ct);
    }

    /// <summary>
    /// Once per database: test events seeded before they had categories get one by their title.
    /// A category the user has chosen stays.
    /// </summary>
    private async Task CategorizeAsync(CancellationToken ct)
    {
        if (await storage.GetAsync<bool>(CategorizedKey, ct))
            return;

        var existing = (await categories.GetAllAsync(ct)).Select(c => c.Id).ToHashSet();
        var events = await calendar.GetAsync(DateTime.MinValue, DateTime.MaxValue, ct);
        foreach (var calendarEvent in events.Where(e => e.Id.StartsWith("seed", StringComparison.Ordinal) && e.CategoryId is null))
        {
            var category = CategoryOf(calendarEvent.Title);
            if (existing.Contains(category))
                await calendar.UpdateAsync(calendarEvent with { CategoryId = category }, ct);
        }

        await storage.SetAsync(CategorizedKey, true, ct);
    }

    private static string CategoryOf(string title) => title switch
    {
        "Робота" => "cat-work",
        "Синхронізація з Оленою" or "Обід із Софією" or "Поїздка до мами" => "cat-meeting",
        "Спортзал" or "Футбол з Андрієм" or "Настільні ігри" => "cat-hobby",
        _ => "cat-study"
    };

    /// <summary>Also used by DemoSeedData.</summary>
    internal static IEnumerable<Person> People() =>
    [
        new("p-vadym", "Вадим Коваленко", Telegram: "@vadym_k", Phone: "+380 50 111 22 33",
            Notes: "Замовник вебзастосунку для обліку складу")
        {
            Preferences = ["віддає перевагу зустрічам увечері, після 18:00", "зустрічі з ним зазвичай тривають 1 годину"],
            Relations = [new Relation(Relation.User, "замовник", new DateOnly(2026, 9, 1))]
        },
        new("p-olena", "Олена Мельник", Email: "olena.melnyk@example.com", Birthday: new DateOnly(2004, 12, 2))
        {
            Preferences = ["зручно зустрічатися зранку, до 12:00", "любить каву без цукру", "код-рев'ю з нею займає близько 30 хвилин"],
            Relations = [new Relation(Relation.User, "колега", new DateOnly(2025, 6, 15))]
        },
        new("p-andriy", "Андрій Шевченко", Phone: "+380 67 222 33 44", Birthday: new DateOnly(2005, 4, 18))
        {
            Preferences = ["грає у футбол щочетверга", "вільний переважно на вихідних", "любить настільні ігри"],
            Relations = [new Relation(Relation.User, "друг", new DateOnly(2018, 9, 1))]
        },
        new("p-maria", "Марія Бондар", Email: "m.bondar@example.edu",
            Notes: "Науковий керівник дипломної роботи; повідомлення надсилати поштою")
        {
            Preferences = ["консультації проводить удень, з 14:00 до 17:00", "консультація триває 30 хвилин"],
            Relations = [new Relation(Relation.User, "керівник", new DateOnly(2026, 2, 10))]
        },
        new("p-ihor", "Ігор Ткаченко", Telegram: "@ihor_tk", Birthday: new DateOnly(2005, 11, 29))
        {
            Preferences = ["захоплюється кібербезпекою", "хоче в подарунок механічну клавіатуру"],
            Relations = [new Relation(Relation.User, "одногрупник", new DateOnly(2023, 9, 1))]
        },
        new("p-natalia", "Наталія Гончар", Nickname: "Мама", Phone: "+380 63 333 44 55", Birthday: new DateOnly(1980, 3, 7))
        {
            Preferences = ["зручно телефонувати ввечері після 19:00", "любить півонії"],
            Relations = [new Relation(Relation.User, "мама")]
        },
        new("p-sofia", "Софія Лисенко", Telegram: "@sofia_design")
        {
            Preferences = ["дизайнерка інтерфейсів", "зручно зустрічатися в обід, о 12:00–14:00"],
            Relations =
            [
                new Relation(Relation.User, "колега", new DateOnly(2026, 1, 20)),
                new Relation("p-olena", "подруга")
            ]
        }
    ];

    /// <summary>Day is counted from Monday of the current week; 7–13 is the next week.</summary>
    private static IEnumerable<(int Day, string From, string To, string Title, string[] Participants)> Events() =>
    [
        (0, "08:30", "13:00", "Пари в університеті", []),
        (0, "18:00", "19:00", "Спортзал", []),
        (1, "09:00", "17:00", "Робота", []),
        (2, "08:30", "13:00", "Пари в університеті", []),
        (2, "19:00", "20:30", "Англійська мова", []),
        (3, "10:00", "13:00", "Пари в університеті", []),
        (3, "14:00", "15:00", "Синхронізація з Оленою", ["Олена Мельник"]),
        (3, "17:00", "20:00", "Футбол з Андрієм", ["Андрій Шевченко"]),
        (4, "09:00", "16:00", "Робота", []),
        (4, "16:00", "16:30", "Консультація з дипломної роботи", ["Марія Бондар"]),
        (4, "20:00", "22:00", "Настільні ігри", ["Андрій Шевченко"]),
        (5, "11:00", "15:00", "Поїздка до мами", ["Наталія Гончар"]),

        (7, "08:30", "13:00", "Пари в університеті", []),
        (7, "18:00", "19:00", "Спортзал", []),
        (8, "09:00", "17:00", "Робота", []),
        (8, "18:00", "21:00", "Хакатон: підготовка", ["Ігор Ткаченко"]),
        (9, "08:30", "13:00", "Пари в університеті", []),
        (9, "19:00", "20:30", "Англійська мова", []),
        (10, "10:00", "13:00", "Пари в університеті", []),
        (10, "18:00", "20:00", "Футбол з Андрієм", ["Андрій Шевченко"]),
        (11, "09:00", "16:00", "Робота", []),
        (11, "12:00", "13:00", "Обід із Софією", ["Софія Лисенко"])
    ];

    internal static IEnumerable<(int DaysAgo, string User, string Assistant)> Episodes() =>
    [
        (9, "Вадим просив показати йому демо модуля звітів, коли той буде готовий.",
            "Занотовано: Вадим чекає на демонстрацію модуля звітів (година, увечері)."),
        (6, "Олена попросила переглянути її код нового API.",
            "Занотовано: потрібне код-рев'ю API для Олени."),
        (3, "Позичив в Андрія книгу «Чистий код», треба повернути.",
            "Занотовано: повернути Андрію книгу «Чистий код».")
    ];
}
