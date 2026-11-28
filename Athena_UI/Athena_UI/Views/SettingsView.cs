using Athena_Core.Core;
using Athena_Core.Modules.Calendar;
using Athena_Core.Modules.People;

namespace Athena_UI.Views
{
    /// <summary>What the settings screen says about the model; the key itself is never held here.</summary>
    public sealed record ModelInfo(string Provider, string Model, string KeyVariable, bool KeyFound);

    public sealed class SettingsView : ContentView, IScreen
    {
        private static readonly (ActionKind Kind, string Title)[] Actions =
        [
            (ActionKind.SavePerson, "Збереження людей, фактів і вашого профілю"),
            (ActionKind.CreateEvent, "Створення подій"),
            (ActionKind.MoveEvent, "Перенесення та зміна подій"),
            (ActionKind.DeleteEvent, "Видалення подій"),
            (ActionKind.Reminder, "Нагадування")
        ];

        private static readonly (AutonomyMode Mode, string Title)[] Modes =
        [
            (AutonomyMode.Ask, "Питати"),
            (AutonomyMode.Auto, "Робити й дати скасувати"),
            (AutonomyMode.Off, "Не змінювати")
        ];


        private readonly IAutonomySettings _autonomy;
        private readonly ICategoryStore _categories;
        private readonly EventCategoryEditor _categoryEditor;
        private readonly TaskSettingsSection _tasks;
        private readonly ICharacterSettings _character;
        private readonly IPersonCategoryStore _personCategories;
        private readonly PersonCategoryEditor _personCategoryEditor;
        private readonly ThemeService _theme;
        private readonly ModelInfo _model;
        private readonly MemorySwitch _memory;
        private readonly IUserContext _context;
        private readonly ChatService _chat;
        private readonly Dialogs _dialogs;
        private readonly ScrollView _scroll = new();

        public SettingsView(
            IAutonomySettings autonomy,
            ICategoryStore categories,
            ThemeService theme,
            ModelInfo model,
            MemorySwitch memory,
            IUserContext context,
            ChatService chat,
            Dialogs dialogs,
            EventCategoryEditor categoryEditor,
            TaskSettingsSection tasks,
            IPersonCategoryStore personCategories,
            PersonCategoryEditor personCategoryEditor,
            ICharacterSettings character)
        {
            _character = character;
            _personCategories = personCategories;
            _personCategoryEditor = personCategoryEditor;
            _categoryEditor = categoryEditor;
            _tasks = tasks;
            _autonomy = autonomy;
            _categories = categories;
            _theme = theme;
            _model = model;
            _memory = memory;
            _context = context;
            _chat = chat;
            _dialogs = dialogs;
            Content = _scroll;
        }

        public async Task RefreshAsync()
        {
            var sections = Ui.Column(16,
                await AutonomyAsync(),
                await CharacterAsync(),
                Section("Задачі",
                    "Події, які програма видаляє сама. Невиконані з високим пріоритетом не видаляються: про них " +
                    "асистент запитає. Скасувати таке видалення не можна.",
                    [.. await _tasks.LinesAsync(Line)]),
                await CategoriesAsync(),
                await PersonCategoriesAsync(),
                ThemeSection(),
                ModelSection(),
                MemorySection(),
                await ContextAsync());
            // The padding leaves room for the shadows of the panels, which the scroll view would cut off.
            sections.WidthRequest = 752;
            sections.HorizontalOptions = LayoutOptions.Center;
            sections.Padding = new Thickness(16, 12, 16, 24);
            _scroll.Content = sections;
        }

        private static View Section(string title, string? explanation, params View[] content)
        {
            var column = Ui.Column(Ui.Space, Ui.Heading(title));
            if (explanation is not null)
                column.Add(Ui.Muted(explanation));
            foreach (var view in content)
                column.Add(view);
            return Ui.Panel(column, 24);
        }

        /// <summary>A caption on the left, the control on the right.</summary>
        private static View Line(string caption, View control)
        {
            var line = new Grid
            {
                ColumnSpacing = 16,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)]
            };
            var label = Ui.Text(caption);
            label.VerticalOptions = LayoutOptions.Center;
            line.Add(label, 0);
            line.Add(control, 1);
            return line;
        }

        private static Switch Toggle(bool value, string name, Func<bool, Task> changed)
        {
            var toggle = new Switch { IsToggled = value };
            SemanticProperties.SetDescription(toggle, name);
            toggle.Toggled += async (_, e) => await changed(e.Value);
            return toggle;
        }

        private async Task<View> AutonomyAsync()
        {
            var lines = new List<View>
            {
                Line("Загальний режим", AutonomySwitch.Create(
                    await _autonomy.GetPresetAsync(),
                    async preset =>
                    {
                        await _autonomy.SetPresetAsync(preset);
                        await RefreshAsync();
                    },
                    horizontal: true))
            };
            foreach (var (kind, title) in Actions)
            {
                var picker = new Picker { ItemsSource = Modes.Select(m => m.Title).ToList(), WidthRequest = 256 };
                var current = await _autonomy.GetAsync(kind);
                picker.SelectedIndex = Array.FindIndex(Modes, m => m.Mode == current);
                SemanticProperties.SetDescription(picker, title);
                picker.SelectedIndexChanged += async (_, _) =>
                {
                    await _autonomy.SetAsync(kind, Modes[picker.SelectedIndex].Mode);
                    // The general mode above may have changed to or from "Власні".
                    await RefreshAsync();
                };
                lines.Add(Line(title, picker));
            }

            return Section("Самостійність асистента",
                "Загальний режим задає всі типи дій одразу. Для кожного типу: спершу питати, робити одразу " +
                "з кнопкою «Скасувати» або не змінювати нічого.", [.. lines]);
        }

        private async Task<View> CharacterAsync()
        {
            var current = await _character.GetAsync();

            View Setting<T>(string title, T selected, (T Value, string Title)[] options,
                Func<AssistantCharacter, T, AssistantCharacter> change) where T : struct, Enum
            {
                var picker = new Picker { ItemsSource = options.Select(o => o.Title).ToList(), WidthRequest = 256 };
                picker.SelectedIndex = Array.FindIndex(options, o => o.Value.Equals(selected));
                SemanticProperties.SetDescription(picker, title);
                picker.SelectedIndexChanged += async (_, _) =>
                    await _character.SetAsync(change(await _character.GetAsync(), options[picker.SelectedIndex].Value));
                return Line(title, picker);
            }

            return Section("Характер асистента", "Діє з наступного повідомлення.",
                Setting("Тон", current.Tone,
                    [(Tone.Friendly, "Дружній"), (Tone.Reserved, "Стриманий")],
                    (c, value) => c with { Tone = value }),
                Setting("Звертання", current.Address,
                    [(AddressForm.Informal, "На «ти»"), (AddressForm.Formal, "На «Ви»")],
                    (c, value) => c with { Address = value }),
                Setting("Проактивність", current.Proactivity,
                    [(Proactivity.Moderate, "Помірно"), (Proactivity.Off, "Вимкнено")],
                    (c, value) => c with { Proactivity = value }));
        }

        private async Task<View> CategoriesAsync()
        {
            var lines = new List<View>();
            foreach (var category in await _categories.GetAllAsync())
                lines.Add(CategoryLine(category.Name, category.Color, "категорію",
                    async () => await EditCategoryAsync(category)));

            var add = Ui.Primary("+ Категорія", async () => await EditCategoryAsync(null));
            add.HorizontalOptions = LayoutOptions.Start;
            lines.Add(add);
            return Section("Категорії подій", "Асистент обирає категорію, коли створює подію.", [.. lines]);
        }

        private async Task<View> PersonCategoriesAsync()
        {
            var lines = new List<View>();
            foreach (var category in await _personCategories.GetAllAsync())
                lines.Add(CategoryLine(category.Name, category.Color, "категорію людей", async () =>
                {
                    if (await _personCategoryEditor.ShowAsync(category))
                        await RefreshAsync();
                }));

            var add = Ui.Primary("+ Категорія людей", async () =>
            {
                if (await _personCategoryEditor.ShowAsync(null))
                    await RefreshAsync();
            });
            add.HorizontalOptions = LayoutOptions.Start;
            lines.Add(add);
            return Section("Категорії людей",
                "Без обраної категорії людина потрапляє до однієї з них за тим, ким вона вам доводиться.", [.. lines]);
        }

        private static View CategoryLine(string title, string colour, string what, Action change)
        {
            var name = Ui.Row(Ui.Space, CategoryColours.Swatch(colour, 16), Ui.Text(title));
            name.VerticalOptions = LayoutOptions.Center;
            var edit = Ui.Secondary("Змінити", change);
            SemanticProperties.SetDescription(edit, $"Змінити {what} {title}");
            var line = new Grid
            {
                ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)]
            };
            line.Add(name, 0);
            line.Add(edit, 1);
            return line;
        }

        private async Task EditCategoryAsync(EventCategory? existing)
        {
            if (await _categoryEditor.ShowAsync(existing))
                await RefreshAsync();
        }

        private View ThemeSection()
        {
            Button Choice(string title, bool dark)
            {
                var button = Ui.Secondary(title, async () =>
                {
                    await _theme.SetAsync(dark);
                    await RefreshAsync();
                });
                if (_theme.IsDark == dark)
                {
                    button.Themed(VisualElement.BackgroundColorProperty, Colour.Accent);
                    button.Themed(Button.TextColorProperty, Colour.OnAccent);
                }

                return button;
            }

            return Section("Тема", null, Ui.Row(Ui.Space, Choice("Темна тема", true), Choice("Світла тема", false)));
        }

        private View ModelSection()
        {
            var note = Ui.Muted(
                "Провайдер і назва моделі задаються у файлі athena.config.json (або змінними ATHENA_PROVIDER, " +
                $"ATHENA_MODEL). Ключ читається зі змінної середовища {_model.KeyVariable}.");
            note.IsVisible = false;
            Button toggle = null!;
            toggle = Ui.Quiet("Для розробника ▾", () =>
            {
                note.IsVisible = !note.IsVisible;
                toggle.Text = note.IsVisible ? "Для розробника ▴" : "Для розробника ▾";
            });
            toggle.HorizontalOptions = LayoutOptions.Start;
            toggle.Padding = new Thickness(0);

            return Section("Модель", null,
                Line("Провайдер", Ui.Text(_model.Provider)),
                Line("Модель", Ui.Text(_model.Model)),
                Line("Ключ доступу",
                    Ui.Text(_model.KeyFound ? "ключ знайдено" : "ключ не знайдено", 14,
                        _model.KeyFound ? Colour.Accent : Colour.Danger)),
                toggle,
                note);
        }

        private View MemorySection() => Section("Пам’ять",
            "Вимкнена пам’ять: асистент не отримує відомостей про вас і людей та нічого не запам’ятовує. " +
            "Перемикання починає нову розмову.",
            Line("Пам’ять увімкнено", Toggle(_memory.Enabled, "Пам’ять увімкнено", async value =>
            {
                if (value == _memory.Enabled)
                    return;

                if (_chat.IsBusy)
                {
                    await _dialogs.ConfirmAsync("Асистент ще відповідає", "Перемкніть пам’ять після відповіді.", "Гаразд");
                    await RefreshAsync();
                    return;
                }

                // The open conversation may already contain what memory gave.
                _chat.StartNew();
                await _memory.SetAsync(value);
            })));

        private async Task<View> ContextAsync()
        {
            var context = await _context.GetAsync();
            var views = new List<View>
            {
                Line("Збирати контекст користувача",
                    Toggle(await _context.IsCollectingAsync(), "Збирати контекст користувача",
                        value => _context.SetCollectingAsync(value)))
            };

            if (context.IsEmpty)
                views.Add(Ui.Muted("Поки що про вас нічого не записано.", 13));
            if (context.Name.Length > 0)
                views.Add(Ui.Text($"Ім’я: {context.Name}", 13));
            foreach (var module in ContextModules.All.Where(context.Summaries.ContainsKey))
                views.Add(Ui.Column(0, Ui.Muted(module), Ui.Text(context.Summaries[module], 13)));

            var view = Ui.Secondary("Переглянути", async () => await EditContextAsync());
            view.HorizontalOptions = LayoutOptions.Start;
            views.Add(view);
            return Section("Контекст користувача",
                "Коротке резюме за модулями. Асистенту передаються лише модулі, потрібні для запиту.", [.. views]);
        }

        private async Task EditContextAsync()
        {
            var context = await _context.GetAsync();
            var name = Ui.Input(context.Name, "Як вас звати");
            var editors = ContextModules.All.ToDictionary(
                module => module,
                module =>
                {
                    var editor = Ui.MultilineInput(
                        string.Join('\n', context.Facts.Where(f => f.Module == module).Select(f => f.Text)),
                        "Кожен факт з нового рядка");
                    SemanticProperties.SetDescription(editor, module);
                    return editor;
                });

            var fields = Ui.Column(16, Ui.Field("Ім’я", name));
            foreach (var (module, editor) in editors)
                fields.Add(Ui.Field(module, editor));
            var saved = await _dialogs.EditAsync(
                "Контекст користувача",
                fields,
                save: async () =>
                {
                    var facts = editors
                        .SelectMany(e => (e.Value.Text ?? "").Replace('\r', '\n')
                            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                            .Select(text => (e.Key, text)))
                        .ToList();
                    await _context.SaveAsync(name.Text ?? "", facts);
                    return null;
                },
                delete: context.IsEmpty
                    ? null
                    : async () =>
                    {
                        await _context.SaveAsync("", []);
                        return null;
                    },
                deleteQuestion: "Усе, що асистент зібрав про вас, буде видалено.");
            if (saved)
                await RefreshAsync();
        }
    }
}
