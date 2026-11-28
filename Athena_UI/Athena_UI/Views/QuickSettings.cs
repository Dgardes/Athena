using Athena_Core.Core;
using Athena_Core.Modules.People;

namespace Athena_UI.Views
{
    /// <summary>The one switch with three positions for how independent the assistant is.</summary>
    public static class AutonomySwitch
    {
        private static readonly (AutonomyPreset Preset, string Title)[] Positions =
        [
            (AutonomyPreset.RepliesOnly, "Лише відповіді"),
            (AutonomyPreset.AlwaysAsk, "Завжди питати"),
            (AutonomyPreset.Autonomous, "Автономно")
        ];

        public static View Create(AutonomyPreset current, Func<AutonomyPreset, Task> choose, bool horizontal)
        {
            Layout buttons = horizontal
                ? new HorizontalStackLayout { Spacing = 4 }
                : new VerticalStackLayout { Spacing = 4 };
            foreach (var (preset, title) in Positions)
            {
                var selected = preset == current;
                var button = Ui.Secondary(title, async () => await choose(preset));
                if (selected)
                {
                    button.Themed(VisualElement.BackgroundColorProperty, Colour.Accent);
                    button.Themed(Button.TextColorProperty, Colour.OnAccent);
                }

                SemanticProperties.SetDescription(button, $"Режим: {title}");
                SemanticProperties.SetHint(button, selected ? "вибрано" : "");
                buttons.Add(button);
            }

            if (current != AutonomyPreset.Custom)
                return buttons;

            // The kinds of actions are set differently from each other.
            return Ui.Column(4, Ui.Muted("Зараз: «Власні»"), buttons);
        }
    }

    /// <summary>
    /// The settings used most, at the bottom of the chat. They are the same stored values as on
    /// the settings tab, read again every time they are shown.
    /// </summary>
    public sealed class QuickSettings : ContentView
    {
        private readonly IAutonomySettings _autonomy;
        private readonly IUserContext _context;
        private readonly VerticalStackLayout _panel = new() { Spacing = Ui.Space, IsVisible = false };
        private readonly Button _toggle;
        private readonly Navigator _navigator;

        public QuickSettings(IAutonomySettings autonomy, IUserContext context, Navigator navigator)
        {
            _autonomy = autonomy;
            _context = context;
            _navigator = navigator;

            _toggle = Ui.Secondary("Швидкі налаштування ▴", async () =>
            {
                _panel.IsVisible = !_panel.IsVisible;
                _toggle!.Text = _panel.IsVisible ? "Швидкі налаштування ▾" : "Швидкі налаштування ▴";
                await RefreshAsync();
            });
            Content = Ui.Column(Ui.Space, _panel, _toggle);
        }

        public async Task RefreshAsync()
        {
            if (!_panel.IsVisible)
                return;

            var preset = await _autonomy.GetPresetAsync();
            var collecting = await _context.IsCollectingAsync();

            var toggle = new Switch { IsToggled = collecting };
            SemanticProperties.SetDescription(toggle, "Зберігати контекст користувача");
            toggle.Toggled += async (_, e) => await _context.SetCollectingAsync(e.Value);
            var label = Ui.Text("Зберігати контекст користувача", 13);
            label.VerticalOptions = LayoutOptions.Center;
            var line = new Grid
            {
                ColumnSpacing = Ui.Space,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)]
            };
            toggle.MinimumWidthRequest = 0;
            toggle.WidthRequest = 56;
            line.Add(label, 0);
            line.Add(toggle, 1);

            var all = Ui.Quiet("Усі налаштування", () => _navigator.Go(Tab.Settings));
            all.HorizontalOptions = LayoutOptions.Start;

            _panel.Clear();
            _panel.Add(Ui.Muted("Самостійність асистента"));
            _panel.Add(AutonomySwitch.Create(preset, async chosen =>
            {
                await _autonomy.SetPresetAsync(chosen);
                await RefreshAsync();
            }, horizontal: false));
            _panel.Add(line);
            _panel.Add(all);
        }
    }
}
