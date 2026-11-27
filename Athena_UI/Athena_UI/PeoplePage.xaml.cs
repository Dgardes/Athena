using Athena_Core.Modules.People;

namespace Athena_UI
{
    public sealed record PersonCard(string Name, string Relation, string Details);

    public partial class PeoplePage : ContentPage
    {
        private readonly IPeopleDirectory _people;
        private readonly AppData _data;

        public PeoplePage(IPeopleDirectory people, AppData data)
        {
            InitializeComponent();
            _people = people;
            _data = data;
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            await _data.EnsureReadyAsync();
            var cards = (await _people.GetAllAsync()).OrderBy(p => p.Name).Select(ToCard).ToList();

            var profile = await _people.GetProfileAsync();
            if (profile.Name.Length > 0 || profile.Routine.Count > 0 || profile.Preferences.Count > 0)
                cards.Insert(0, ToProfileCard(profile));
            People.ItemsSource = cards;
        }

        private static PersonCard ToProfileCard(Person profile)
        {
            var details = profile.Routine.Select(r => $"Розклад: {r}").Concat(profile.Preferences);
            var name = profile.Name.Length > 0 ? $"Я — {profile.Name}" : "Я";
            return new PersonCard(name, "ваш профіль", string.Join(Environment.NewLine, details));
        }

        private static PersonCard ToCard(Person person)
        {
            var details = new List<string>(person.Preferences);
            if (person.Birthday is { } birthday)
                details.Add($"День народження: {birthday:dd.MM.yyyy}");

            var contacts = string.Join(" · ", new[] { person.Phone, person.Email, person.Telegram }.Where(c => c is not null));
            if (contacts.Length > 0)
                details.Add(contacts);
            if (person.Notes is not null)
                details.Add(person.Notes);

            var relation = string.Join(", ", person.Relations.Where(r => r.PersonId == Relation.User).Select(r => r.Type));
            var name = person.Nickname is null ? person.Name : $"{person.Name} («{person.Nickname}»)";
            return new PersonCard(name, relation, string.Join(Environment.NewLine, details));
        }
    }
}
