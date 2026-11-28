using System.Globalization;
using Athena_Core.Modules.People;

namespace Athena_UI.Views
{
    /// <summary>The dialog to add, view, change or delete a person by hand.</summary>
    public sealed class PersonEditor(
        Dialogs dialogs,
        IPeopleEditor editor,
        IPeopleDirectory directory,
        IPersonCategoryStore categoryStore,
        PersonCategoryEditor categoryEditor)
    {
        private const string ByRelation = "За зв’язком зі мною";
        private const string DateFormat = "dd.MM.yyyy";

        /// <summary>A new person with the name already filled in, e.g. from the event dialog.</summary>
        /// <returns>The saved person, or null when the user cancelled.</returns>
        public async Task<Person?> AddAsync(string suggestedName)
        {
            var before = (await directory.GetAllAsync()).Select(p => p.Id).ToHashSet();
            return await ShowAsync(null, suggestedName)
                ? (await directory.GetAllAsync()).FirstOrDefault(p => !before.Contains(p.Id))
                : null;
        }

        public async Task<bool> ShowAsync(Person? existing, string suggestedName = "")
        {
            var person = existing ?? new Person("", suggestedName);
            var others = (await directory.GetAllAsync())
                .Where(p => p.Id != person.Id)
                .OrderBy(p => p.Name)
                .ToList();

            var name = Ui.Input(person.Name, "Ім’я та прізвище");
            var nickname = Ui.Input(person.Nickname, "Як ви називаєте цю людину");

            // A card refers to its category by name.
            async Task<IReadOnlyList<Choice>> Categories() =>
                (await categoryStore.GetAllAsync()).Select(c => new Choice(c.Name, c.Name)).ToList();

            var (category, selectedCategory) = await ChoicePicker.CreateAsync(
                "Категорія", person.Category, ByRelation, "+ Нова категорія", Categories,
                async () => (await categoryEditor.AddAsync())?.Name);

            var relation = Ui.Input(
                string.Join(", ", person.Relations.Where(r => r.PersonId == Relation.User).Select(r => r.Type)),
                "друг, колега, замовник… (через кому)");
            var phone = Ui.Input(person.Phone, "+380 …");
            var email = Ui.Input(person.Email, "name@example.com");
            var telegram = Ui.Input(person.Telegram, "@username");
            var birthday = Ui.Input(person.Birthday?.ToString(DateFormat, CultureInfo.InvariantCulture), "дд.мм.рррр");
            var preferences = Ui.MultilineInput(string.Join('\n', person.Preferences), "Кожен факт з нового рядка", 80);
            var notes = Ui.MultilineInput(person.Notes, "Нотатки");

            // Relations with other people, one row each.
            var links = new VerticalStackLayout { Spacing = Ui.Space };
            var rows = new List<(Entry Type, Picker Other, Relation? Original)>();

            void AddLink(Relation? link)
            {
                var type = Ui.Input(link?.Type, "хто: дружина, брат…");
                type.WidthRequest = 176;
                var other = new Picker { ItemsSource = others.Select(p => p.Name).ToList(), WidthRequest = 224 };
                // A title would be drawn above the list and push it out of line with the field.
                SemanticProperties.SetDescription(other, "кого");
                other.SelectedIndex = link is null ? -1 : others.FindIndex(p => p.Id == link.PersonId);

                var row = (type, other, link);
                rows.Add(row);
                View view = null!;
                view = Ui.Row(Ui.Space, type, other, Ui.IconButton(Glyph.Close, "Прибрати зв’язок", () =>
                {
                    rows.Remove(row);
                    links.Remove(view);
                }));
                links.Add(view);
            }

            foreach (var link in person.Relations.Where(r => r.PersonId != Relation.User))
                AddLink(link);
            var addLink = Ui.Secondary("+ Зв’язок", () => AddLink(null));
            addLink.HorizontalOptions = LayoutOptions.Start;

            var incoming = others
                .SelectMany(o => o.Relations.Where(r => r.PersonId == person.Id && person.Id.Length > 0)
                    .Select(r => $"{o.Name} — {r.Type}"))
                .ToList();

            var fields = Ui.Column(16,
                Ui.Field("Ім’я", name),
                Ui.Field("Прізвисько", nickname),
                Ui.Field("Категорія", category),
                Ui.Field("Ким доводиться мені", relation),
                Ui.Field("Телефон", phone),
                Ui.Field("Пошта", email),
                Ui.Field("Telegram", telegram),
                Ui.Field("День народження", birthday),
                Ui.Field("Факти та вподобання", preferences),
                Ui.Field("Нотатки", notes),
                Ui.Field("Ким доводиться іншим людям", Ui.Column(Ui.Space, links, addLink)));
            if (incoming.Count > 0)
                fields.Add(Ui.Field("Зв’язки інших із цією людиною", Ui.Text(string.Join('\n', incoming), 13)));
            return await dialogs.EditAsync(
                existing is null ? "Нова людина" : person.Name,
                fields,
                save: () =>
                {
                    DateOnly? born = null;
                    if (!string.IsNullOrWhiteSpace(birthday.Text))
                    {
                        if (!DateOnly.TryParseExact(birthday.Text.Trim(), "d.M.yyyy", CultureInfo.InvariantCulture,
                                DateTimeStyles.None, out var date))
                            return Task.FromResult<string?>("День народження задається як дд.мм.рррр.");
                        born = date;
                    }

                    if (rows.Any(r => string.IsNullOrWhiteSpace(r.Type.Text) != (r.Other.SelectedIndex < 0)))
                        return Task.FromResult<string?>("У кожному зв’язку вкажіть і хто, і кого, або приберіть рядок.");

                    // Dates of relations that stay are kept.
                    var relations = Words(relation.Text, ',')
                        .Select(type => person.Relations.FirstOrDefault(r => r.PersonId == Relation.User && r.Type == type)
                            ?? new Relation(Relation.User, type))
                        .ToList();
                    relations.AddRange(rows
                        .Where(r => r.Other.SelectedIndex >= 0)
                        .Select(r => new Relation(others[r.Other.SelectedIndex].Id, r.Type.Text!.Trim(), r.Original?.Since)));

                    return editor.SavePersonAsync(person with
                    {
                        Name = name.Text ?? "",
                        Nickname = Value(nickname.Text),
                        Category = selectedCategory(),
                        Phone = Value(phone.Text),
                        Email = Value(email.Text),
                        Telegram = Value(telegram.Text),
                        Birthday = born,
                        Notes = Value(notes.Text),
                        Preferences = Words((preferences.Text ?? "").Replace('\r', '\n'), '\n'),
                        Relations = relations
                    });
                },
                delete: existing is null
                    ? null
                    : async () =>
                    {
                        await editor.DeletePersonAsync(person.Id);
                        return null;
                    },
                deleteQuestion: $"Картку «{person.Name}» буде видалено.");
        }

        private static string? Value(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

        private static List<string> Words(string? text, char separator) =>
            (text ?? "").Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
    }
}
