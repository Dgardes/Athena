using Athena_Core.Core;
using Athena_Core.Modules.Calendar;
using Athena_Core.Modules.People;
using Athena_UI.Logic;
using Athena_UI.Views;

namespace Athena_UI
{
    /// <summary>People as cards; search, category and order on the left, the day on the right.</summary>
    public partial class PeoplePage : ContentView, IScreen
    {
        private const double MinCardWidth = 248;
        private const double Gap = 16;

        private static readonly (string Title, PeopleSort Sort)[] Sorts =
        [
            ("За алфавітом", PeopleSort.Alphabet),
            ("Нещодавні", PeopleSort.Recent),
            ("Найближчі дні народження", PeopleSort.Birthday)
        ];

        private readonly IPeopleDirectory _people;
        private readonly ICalendarProvider _calendar;
        private readonly ICategoryStore _categories;
        private readonly IPersonCategoryStore _groups;
        private readonly PersonEditor _editor;
        private readonly DayPanel _day;
        private readonly TimeProvider _clock;

        private readonly Entry _search = Ui.Input("", "Ім’я, телефон, telegram, пошта");
        private readonly VerticalStackLayout _filter = new() { Spacing = 4 };
        private readonly Picker _sort;
        private readonly Grid _cards = new()
        {
            ColumnSpacing = Gap,
            RowSpacing = Gap,
            // Room for the outline of a highlighted card and for the scroll bar.
            Padding = new Thickness(4, 4, 16, 4)
        };
        private readonly List<View> _shown = [];
        private int _columns;
        private string? _category;
        private int _version;

        public PeoplePage(
            IPeopleDirectory people,
            ICalendarProvider calendar,
            ICategoryStore categories,
            PersonEditor editor,
            DayPanel day,
            TimeProvider clock,
            IPersonCategoryStore groups)
        {
            InitializeComponent();
            _groups = groups;
            _cards.SizeChanged += (_, _) =>
            {
                if (ColumnsFor(_cards.Width) != _columns)
                    Arrange();
            };
            _people = people;
            _calendar = calendar;
            _categories = categories;
            _editor = editor;
            _day = day;
            _clock = clock;

            SemanticProperties.SetDescription(_search, "Пошук людей");
            _search.TextChanged += async (_, _) => await ShowCardsAsync();
            _sort = new Picker { ItemsSource = Sorts.Select(s => s.Title).ToList(), SelectedIndex = 0 };
            SemanticProperties.SetDescription(_sort, "Порядок");
            _sort.SelectedIndexChanged += async (_, _) => await ShowCardsAsync();
            // A change in the day panel may change who is highlighted.
            _day.Changed += async () => await ShowCardsAsync();

            var left = new ScrollView
            {
                Content = Ui.Column(16,
                    Ui.Field("Пошук", _search),
                    Ui.Field("Категорії", _filter),
                    Ui.Field("Порядок", _sort))
            };

            var add = Ui.Primary("+ Людина", async () =>
            {
                if (await _editor.ShowAsync(null))
                    await RefreshAsync();
            });
            add.HorizontalOptions = LayoutOptions.Start;

            var center = Ui.Panel(Ui.Stretch(1, add, new ScrollView { Content = _cards }));
            Content = new SideLayout(left, center, _day);
        }

        public async Task RefreshAsync()
        {
            await ShowCardsAsync();
            await _day.RefreshAsync();
        }

        private async Task ShowCardsAsync()
        {
            var version = ++_version;
            var people = await _people.GetAllAsync();
            var events = await _calendar.GetAsync(DateTime.MinValue, DateTime.MaxValue);
            var categories = await _categories.GetAllAsync();
            var groups = await _groups.GetAllAsync();
            // Typing may have started a newer search meanwhile.
            if (version != _version)
                return;

            var now = _clock.GetLocalNow().DateTime;
            var search = _search.Text;
            var found = PeopleBrowser.Browse(people, events, now, search, null,
                Sorts[Math.Max(_sort.SelectedIndex, 0)].Sort, groups);
            // The chosen category may have been renamed or deleted since.
            if (_category is not null && groups.All(g => g.Name != _category))
                _category = null;
            DrawFilter(found, groups);

            _shown.Clear();
            var shown = found.Where(m => _category is null || m.Category == _category).ToList();
            if (shown.Count == 0)
                _shown.Add(Ui.Muted(people.Count == 0 ? "Поки нікого немає" : "Нікого не знайдено", 14));
            foreach (var match in shown)
                _shown.Add(Card(match, people, categories, groups));
            Arrange();
        }

        private static int ColumnsFor(double width) => CardGrid.Columns(width - 20, MinCardWidth, Gap);

        /// <summary>Equal columns filling the width, as many as fit.</summary>
        private void Arrange()
        {
            _columns = ColumnsFor(_cards.Width);
            _cards.Clear();
            _cards.ColumnDefinitions.Clear();
            _cards.RowDefinitions.Clear();
            for (var i = 0; i < _columns; i++)
                _cards.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            for (var i = 0; i < _shown.Count; i++)
            {
                if (i % _columns == 0)
                    _cards.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                _cards.Add(_shown[i], i % _columns, i / _columns);
            }
        }

        /// <summary>The categories with the number of people the search leaves in each.</summary>
        private void DrawFilter(IReadOnlyList<PersonMatch> found, IReadOnlyList<PersonCategory> groups)
        {
            _filter.Clear();
            Add(null, "Усі", found.Count);
            foreach (var category in groups.Select(g => g.Name))
            {
                var count = found.Count(m => m.Category == category);
                if (count > 0 || category == _category)
                    Add(category, category, count);
            }

            void Add(string? category, string title, int count)
            {
                var selected = category == _category;
                var button = Ui.Quiet($"{title} · {count}", async () =>
                {
                    _category = category;
                    await ShowCardsAsync();
                });
                button.Padding = new Thickness(8, 4);
                if (selected)
                {
                    button.Themed(VisualElement.BackgroundColorProperty, Colour.Raised);
                    button.Themed(Button.TextColorProperty, Colour.Accent);
                }

                _filter.Add(button);
            }
        }

        private View Card(
            PersonMatch match,
            IReadOnlyList<Person> people,
            IReadOnlyList<EventCategory> categories,
            IReadOnlyList<PersonCategory> groups)
        {
            var person = match.Person;
            var name = person.Nickname is null ? person.Name : $"{person.Name} («{person.Nickname}»)";
            var relation = string.Join(", ", person.Relations.Where(r => r.PersonId == Relation.User).Select(r => r.Type));
            var group = Ui.Row(Ui.Space,
                CategoryColours.Swatch(groups.FirstOrDefault(g => g.Name == match.Category)?.Color ?? "#808080", 8),
                Ui.Text(relation.Length > 0 ? $"{match.Category} · {relation}" : match.Category, 12, Colour.Accent));
            var body = Ui.Column(4, Ui.Text(name, 15, bold: true), group);

            var about = person.Notes ?? string.Join("; ", person.Preferences.Take(2));
            if (about.Length > 0)
            {
                var text = Ui.Muted(about);
                text.MaxLines = 3;
                text.LineBreakMode = LineBreakMode.TailTruncation;
                body.Add(text);
            }

            foreach (var link in Links(person, people))
                body.Add(Ui.Text(link, 12));

            var contacts = string.Join("\n", new[] { person.Phone, person.Email, person.Telegram }.Where(c => c is not null));
            if (contacts.Length > 0)
                body.Add(Ui.Muted(contacts, 11));
            if (match.FoundIn is not null)
                body.Add(Ui.Text($"Знайдено: {match.FoundIn}", 11, Colour.Accent));

            var card = Ui.Card(body, radius: 16, padding: 16);
            if (match.Today is { } today)
            {
                // Takes part today: first in the list and outlined in the colour of the event's category.
                var colour = categories.FirstOrDefault(c => c.Id == today.CategoryId)?.Color;
                if (colour is null)
                    card.Themed(Border.StrokeProperty, Colour.Accent2);
                else
                    card.Stroke = new SolidColorBrush(Color.FromArgb(colour));
                card.StrokeThickness = 2;
                body.Insert(0, Ui.Text($"Сьогодні {today.Start:HH:mm} · {today.Title}", 11, bold: true));
            }

            card.VerticalOptions = LayoutOptions.Start;
            card.OnTap(async () =>
            {
                if (await _editor.ShowAsync(person))
                    await RefreshAsync();
            });
            SemanticProperties.SetDescription(card, $"Картка: {person.Name}");
            return card;
        }

        /// <summary>Relations between people, seen from both ends.</summary>
        private static IEnumerable<string> Links(Person person, IReadOnlyList<Person> people)
        {
            foreach (var relation in person.Relations.Where(r => r.PersonId != Relation.User))
            {
                if (people.FirstOrDefault(p => p.Id == relation.PersonId) is { } other)
                    yield return $"↔ {relation.Type} → {other.Name}";
            }

            foreach (var other in people)
            {
                foreach (var relation in other.Relations.Where(r => r.PersonId == person.Id))
                    yield return $"↔ {other.Name} — {relation.Type}";
            }
        }
    }
}
