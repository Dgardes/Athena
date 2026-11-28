using Athena_Core.Modules.People;

namespace Athena_UI.Views
{
    /// <summary>
    /// The participants of an event: chosen from the People Graph while typing; a person who
    /// is not there yet can be added on the spot.
    /// </summary>
    public sealed class ParticipantPicker : ContentView
    {
        private const int Suggestions = 5;

        private readonly List<Person> _people;
        private readonly List<string> _chosen;
        private readonly Func<string, Task<Person?>> _addPerson;
        private readonly FlexLayout _chips = new() { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap };
        private readonly VerticalStackLayout _suggestions = new() { Spacing = 4 };
        private readonly Entry _input = Ui.Input("", "Почніть вводити ім’я");

        public ParticipantPicker(
            IReadOnlyList<Person> people, IReadOnlyList<string> chosen, Func<string, Task<Person?>> addPerson)
        {
            _people = people.ToList();
            _chosen = chosen.ToList();
            _addPerson = addPerson;

            SemanticProperties.SetDescription(_input, "Учасники");
            // Enter chooses a suggestion here instead of saving the dialog.
            _input.StyleId = Dialogs.OwnEnter;
            _input.TextChanged += (_, _) => ShowSuggestions();
            _input.Completed += (_, _) =>
            {
                if (PeopleBrowser.Suggest(_people, _input.Text, _chosen, 1).FirstOrDefault() is { } first)
                    Choose(first.Name);
            };

            Content = Ui.Column(4, _chips, _input, _suggestions);
            ShowChosen();
        }

        public IReadOnlyList<string> Participants => _chosen;

        private void Choose(string name)
        {
            if (!_chosen.Contains(name, StringComparer.OrdinalIgnoreCase))
                _chosen.Add(name);
            _input.Text = "";
            ShowChosen();
            ShowSuggestions();
        }

        private void ShowChosen()
        {
            _chips.Clear();
            _chips.IsVisible = _chosen.Count > 0;
            foreach (var name in _chosen)
            {
                var remove = Ui.Secondary($"{name}  ✕", () =>
                {
                    _chosen.Remove(name);
                    ShowChosen();
                });
                remove.Margin = new Thickness(0, 0, 4, 4);
                SemanticProperties.SetDescription(remove, $"Прибрати учасника: {name}");
                _chips.Add(remove);
            }
        }

        private void ShowSuggestions()
        {
            _suggestions.Clear();
            var text = _input.Text?.Trim() ?? "";
            if (text.Length == 0)
                return;

            foreach (var person in PeopleBrowser.Suggest(_people, text, _chosen, Suggestions))
            {
                var title = person.Nickname is null ? person.Name : $"{person.Name} («{person.Nickname}»)";
                var button = Ui.Secondary(title, () => Choose(person.Name));
                button.HorizontalOptions = LayoutOptions.Start;
                _suggestions.Add(button);
            }

            if (_people.Any(p => p.Name.Equals(text, StringComparison.OrdinalIgnoreCase)))
                return;

            var add = Ui.Quiet($"+ Нова людина «{text}»", async () =>
            {
                if (await _addPerson(text) is not { } person)
                    return;

                _people.Add(person);
                Choose(person.Name);
            });
            add.HorizontalOptions = LayoutOptions.Start;
            _suggestions.Add(add);
        }
    }
}
