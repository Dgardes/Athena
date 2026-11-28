using System.Globalization;
using Athena_Core.Core;
using Athena_Core.Modules.Calendar;
using Athena_Core.Modules.People;
using Athena_UI.Logic;

namespace Athena_UI.Views
{
    /// <summary>The dialog to add, view, change, move or delete an event by hand.</summary>
    public sealed class EventEditor(
        Dialogs dialogs,
        ICalendarEditor editor,
        ICategoryStore categories,
        EventCategoryEditor categoryEditor,
        IPeopleDirectory people,
        PersonEditor personEditor,
        TimeProvider clock)
    {
        private const string NoCategory = "Без категорії";
        private const string NewCategory = "+ Нова категорія";
        private const int WeekMinutes = 7 * 24 * 60;

        private static readonly (string Title, int Minutes)[] Reminders =
        [
            ("Без нагадування", 0),
            ("За 10 хвилин", 10),
            ("За 30 хвилин", 30),
            ("За 1 годину", 60),
            ("За 1 день", 24 * 60),
            ("За тиждень", WeekMinutes),
            ("За місяць", 30 * 24 * 60)
        ];

        private static readonly (string Title, TaskPriority Priority)[] Priorities =
        [
            ("Низький", TaskPriority.Low),
            ("Звичайний", TaskPriority.Normal),
            ("Високий", TaskPriority.High)
        ];

        public Task<bool> AddAsync(DateTime day)
        {
            var now = clock.GetLocalNow().DateTime;
            // The next full hour today, otherwise the morning.
            var hour = day.Date == now.Date ? Math.Min(now.Hour + 1, 23) : 10;
            return ShowDialogAsync(null, day.Date.AddHours(hour), day.Date.AddHours(hour + 1), 60);
        }

        public async Task<bool> EditAsync(CalendarEvent calendarEvent) =>
            await ShowDialogAsync(calendarEvent, calendarEvent.Start, calendarEvent.End,
                await editor.ReminderMinutesAsync(calendarEvent));

        private static Entry Clock(DateTime time, string name)
        {
            var entry = Ui.Input(time.ToString("HH:mm", CultureInfo.InvariantCulture), "14:30");
            entry.WidthRequest = 96;
            SemanticProperties.SetDescription(entry, name);
            // "1800" or "18.00" turns into "18:00" as soon as the field is left.
            entry.Unfocused += (_, _) =>
            {
                if (TimeInput.Parse(entry.Text) is { } parsed)
                    entry.Text = TimeInput.Format(parsed);
            };
            return entry;
        }

        /// <summary>The category list with its last item opening the dialog for a new category.</summary>
        private async Task<(Picker Picker, Func<string?> Selected)> CategoryPickerAsync(string? selected)
        {
            var all = await categories.GetAllAsync();
            var picker = new Picker();
            SemanticProperties.SetDescription(picker, "Категорія");
            var filling = false;
            var chosen = selected;

            void Fill()
            {
                filling = true;
                picker.ItemsSource = new[] { NoCategory }.Concat(all.Select(c => c.Name)).Append(NewCategory).ToList();
                picker.SelectedIndex = all.ToList().FindIndex(c => c.Id == chosen) + 1;
                filling = false;
            }

            picker.SelectedIndexChanged += (_, _) =>
            {
                var index = picker.SelectedIndex;
                if (filling || index < 0)
                    return;

                if (index <= all.Count)
                {
                    chosen = index == 0 ? null : all[index - 1].Id;
                    return;
                }

                // After the drop-down has closed: the list cannot be replaced while it is choosing.
                picker.Dispatcher.Dispatch(async () =>
                {
                    if (await categoryEditor.AddAsync() is { } created)
                    {
                        all = await categories.GetAllAsync();
                        chosen = created.Id;
                    }

                    Fill();
                });
            };
            Fill();
            return (picker, () => chosen);
        }

        private async Task<bool> ShowDialogAsync(CalendarEvent? existing, DateTime start, DateTime end, int reminder)
        {
            var (category, selectedCategory) = await CategoryPickerAsync(existing?.CategoryId);

            var priority = new Picker { ItemsSource = Priorities.Select(p => p.Title).ToList(), WidthRequest = 192 };
            priority.SelectedIndex = Array.FindIndex(Priorities, p => p.Priority == (existing?.Priority ?? TaskPriority.Normal));
            SemanticProperties.SetDescription(priority, "Пріоритет");
            var done = new CheckBox { IsChecked = existing?.Done ?? false, MinimumWidthRequest = 32, WidthRequest = 32 }
                .Themed(CheckBox.ColorProperty, Colour.Accent);
            SemanticProperties.SetDescription(done, "Готово");

            var title = Ui.Input(existing?.Title, "Назва події");
            SemanticProperties.SetDescription(title, "Назва");
            var description = Ui.MultilineInput(existing?.Description, "Деталі, посилання, що взяти з собою", 64);
            SemanticProperties.SetDescription(description, "Опис");
            var date = new DatePicker { Date = start.Date, Format = "dd.MM.yyyy" };
            // Plain fields: the Windows time picker is too wide to put two next to a date.
            var from = Clock(start, "Початок");
            var to = Clock(end, "Кінець");
            var participants = new ParticipantPicker(
                await people.GetAllAsync(), existing?.Participants ?? [], personEditor.AddAsync);

            var options = Reminders.ToList();
            if (options.All(o => o.Minutes != reminder))
                options.Add(($"За {reminder.ToString(CultureInfo.InvariantCulture)} хв", reminder));
            var remind = new Picker { ItemsSource = options.Select(o => o.Title).ToList() };
            remind.SelectedIndex = options.FindIndex(o => o.Minutes == reminder);

            var times = Ui.Row(16,
                Ui.Field("Дата", date),
                Ui.Field("Початок", from),
                Ui.Field("Кінець", to));

            var fields = Ui.Column(16,
                Ui.Field("Назва", title),
                times,
                Ui.Field("Категорія", category),
                Ui.Row(16, Ui.Field("Пріоритет", priority), Ui.Field("Готово", done)),
                Ui.Field("Учасники", participants),
                Ui.Field("Нагадати", remind),
                Ui.Field("Опис", description));

            return await dialogs.EditAsync(
                existing is null ? "Нова подія" : "Подія",
                fields,
                save: () =>
                {
                    var day = (date.Date ?? start.Date).Date;
                    if (TimeInput.Parse(from.Text) is not { } startTime || TimeInput.Parse(to.Text) is not { } endTime)
                        return Task.FromResult<string?>("Не вдалося розпізнати час. Наприклад: 14:30, 1430 або 14.");

                    var begins = day + startTime;
                    var ends = day + endTime;
                    // "00:00" as the end means midnight after the start.
                    if (ends.TimeOfDay == TimeSpan.Zero)
                        ends = ends.AddDays(1);

                    var minutes = options[Math.Max(remind.SelectedIndex, 0)].Minutes;
                    var now = clock.GetLocalNow().DateTime;
                    // A distant reminder that cannot fire any more would be dropped without a word.
                    if (minutes >= WeekMinutes && begins > now && begins.AddMinutes(-minutes) <= now)
                        return Task.FromResult<string?>("Час такого нагадування вже минув — оберіть ближче.");

                    return editor.SaveAsync(new EventDraft(
                        existing?.Id, title.Text ?? "", begins, ends, participants.Participants.ToList(),
                        minutes, selectedCategory(), description.Text?.Replace('\r', '\n'),
                        Priorities[Math.Max(priority.SelectedIndex, 0)].Priority, done.IsChecked));
                },
                delete: existing is null ? null : () => editor.DeleteAsync(existing.Id),
                deleteQuestion: $"Подію «{existing?.Title}» та її нагадування буде видалено.");
        }
    }
}
