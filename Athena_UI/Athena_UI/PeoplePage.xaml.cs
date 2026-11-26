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
            People.ItemsSource = (await _people.GetAllAsync()).OrderBy(p => p.Name).Select(ToCard).ToList();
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
