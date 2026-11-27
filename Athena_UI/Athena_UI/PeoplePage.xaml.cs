using Athena_Core.Modules.People;

namespace Athena_UI
{
    public partial class PeoplePage : ContentView, IScreen
    {
        private readonly IPeopleDirectory _people;

        public PeoplePage(IPeopleDirectory people)
        {
            InitializeComponent();
            _people = people;
        }

        public async Task RefreshAsync()
        {
            var list = Ui.Column(Ui.Space);
            foreach (var person in (await _people.GetAllAsync()).OrderBy(p => p.Name))
                list.Add(Ui.Text(person.Name));
            Content = Ui.Panel(new ScrollView { Content = list });
        }
    }
}
