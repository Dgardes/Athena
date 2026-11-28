using Athena_Core.Modules.Calendar;
using Athena_Core.Modules.People;

namespace Athena_UI.Views
{
    /// <summary>The dialog for a name and a colour, which is all a category consists of.</summary>
    public static class NameColourDialog
    {
        public static readonly string[] Presets =
            ["#7FAEF5", "#F2A766", "#C3A1EE", "#4FCBBE", "#F08C9B", "#E8CC5A", "#8FD174", "#B8C2CC"];

        /// <param name="save">Returns an error text, or null when saved.</param>
        /// <param name="delete">Null hides the button.</param>
        public static Task<bool> ShowAsync(
            Dialogs dialogs,
            string title,
            string name,
            string colour,
            Func<string, string, Task<string?>> save,
            Func<Task<string?>>? delete = null,
            string deleteQuestion = "")
        {
            var nameInput = Ui.Input(name, "Назва категорії");
            SemanticProperties.SetDescription(nameInput, "Назва категорії");
            var colourInput = Ui.Input(colour, "#RRGGBB");
            colourInput.WidthRequest = 128;
            colourInput.HorizontalOptions = LayoutOptions.Start;
            SemanticProperties.SetDescription(colourInput, "Колір");

            var swatches = new HorizontalStackLayout { Spacing = Ui.Space };
            foreach (var preset in Presets)
            {
                var swatch = new Button
                {
                    BackgroundColor = Color.FromArgb(preset),
                    WidthRequest = 32,
                    HeightRequest = 32,
                    MinimumWidthRequest = 32,
                    CornerRadius = 8
                };
                swatch.Clicked += (_, _) => colourInput.Text = preset;
                SemanticProperties.SetDescription(swatch, $"Колір {preset}");
                swatches.Add(swatch);
            }

            return dialogs.EditAsync(
                title,
                Ui.Column(16, Ui.Field("Назва", nameInput), Ui.Field("Колір", Ui.Column(Ui.Space, swatches, colourInput))),
                save: () => save(nameInput.Text ?? "", (colourInput.Text ?? "").Trim()),
                delete: delete,
                deleteQuestion: deleteQuestion);
        }
    }

    /// <summary>People categories, edited from the settings and from the person dialog.</summary>
    public sealed class PersonCategoryEditor(Dialogs dialogs, IPersonCategoryStore categories)
    {
        public Task<bool> ShowAsync(PersonCategory? existing) => NameColourDialog.ShowAsync(
            dialogs,
            existing is null ? "Нова категорія людей" : "Категорія людей",
            existing?.Name ?? "",
            existing?.Color ?? NameColourDialog.Presets[0],
            save: (name, colour) => categories.SaveAsync(new PersonCategory(existing?.Id ?? "", name, colour)),
            delete: existing is null || existing.Id == PersonCategory.Others
                ? null
                : () => categories.DeleteAsync(existing.Id),
            deleteQuestion: $"Люди з категорії «{existing?.Name}» знову групуватимуться за зв’язком із вами.");

        /// <returns>The category just created, or null when the user cancelled.</returns>
        public async Task<PersonCategory?> AddAsync()
        {
            var before = (await categories.GetAllAsync()).Select(c => c.Id).ToHashSet();
            return await ShowAsync(null)
                ? (await categories.GetAllAsync()).FirstOrDefault(c => !before.Contains(c.Id))
                : null;
        }
    }

    /// <summary>Event categories, edited from the settings and from the event dialog.</summary>
    public sealed class EventCategoryEditor(Dialogs dialogs, ICategoryStore categories)
    {
        public Task<bool> ShowAsync(EventCategory? existing) => NameColourDialog.ShowAsync(
            dialogs,
            existing is null ? "Нова категорія подій" : "Категорія подій",
            existing?.Name ?? "",
            existing?.Color ?? NameColourDialog.Presets[0],
            save: (name, colour) => categories.SaveAsync(new EventCategory(existing?.Id ?? "", name, colour)),
            delete: existing is null
                ? null
                : async () =>
                {
                    await categories.DeleteAsync(existing.Id);
                    return null;
                },
            deleteQuestion: $"Події категорії «{existing?.Name}» залишаться без категорії.");

        /// <returns>The category just created, or null when the user cancelled.</returns>
        public async Task<EventCategory?> AddAsync()
        {
            var before = (await categories.GetAllAsync()).Select(c => c.Id).ToHashSet();
            return await ShowAsync(null)
                ? (await categories.GetAllAsync()).FirstOrDefault(c => !before.Contains(c.Id))
                : null;
        }
    }
}
