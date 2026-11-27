using System.Globalization;
using Athena_Core.Core;
using Athena_Core.Modules.Calendar;

namespace Athena_UI.Views
{
    /// <summary>The dialog to add, view, change, move or delete an event by hand.</summary>
    public sealed class EventEditor(Dialogs dialogs, ICalendarEditor editor, ICategoryStore categories, TimeProvider clock)
    {
        private static readonly (string Title, int Minutes)[] Reminders =
        [
            ("Без нагадування", 0),
            ("За 10 хвилин", 10),
            ("За 30 хвилин", 30),
            ("За 1 годину", 60),
            ("За 1 день", 24 * 60)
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
            return entry;
        }

        private static TimeSpan? ParseTime(string? text) =>
            TimeOnly.TryParseExact((text ?? "").Trim().Replace('.', ':'), "H:mm", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var time)
                ? time.ToTimeSpan()
                : null;

        private async Task<bool> ShowDialogAsync(CalendarEvent? existing, DateTime start, DateTime end, int reminder)
        {
            var all = await categories.GetAllAsync();
            var names = new List<string> { "Без категорії" };
            names.AddRange(all.Select(c => c.Name));
            var category = new Picker { ItemsSource = names };
            category.SelectedIndex = all.ToList().FindIndex(c => c.Id == existing?.CategoryId) + 1;
            SemanticProperties.SetDescription(category, "Категорія");

            var title = Ui.Input(existing?.Title, "Назва події");
            var date = new DatePicker { Date = start.Date, Format = "dd.MM.yyyy" };
            // Plain fields: the Windows time picker is too wide to put two next to a date.
            var from = Clock(start, "Початок");
            var to = Clock(end, "Кінець");
            var participants = Ui.Input(existing is null ? "" : string.Join(", ", existing.Participants), "Імена через кому");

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
                Ui.Field("Учасники", participants),
                Ui.Field("Нагадати", remind));

            return await dialogs.EditAsync(
                existing is null ? "Нова подія" : "Подія",
                fields,
                save: () =>
                {
                    var day = (date.Date ?? start.Date).Date;
                    if (ParseTime(from.Text) is not { } startTime || ParseTime(to.Text) is not { } endTime)
                        return Task.FromResult<string?>("Вкажіть час у форматі ГГ:хх, наприклад 14:30.");

                    var begins = day + startTime;
                    var ends = day + endTime;
                    // "00:00" as the end means midnight after the start.
                    if (ends.TimeOfDay == TimeSpan.Zero)
                        ends = ends.AddDays(1);

                    var people = (participants.Text ?? "")
                        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    return editor.SaveAsync(new EventDraft(
                        existing?.Id, title.Text ?? "", begins, ends, people,
                        options[Math.Max(remind.SelectedIndex, 0)].Minutes,
                        category.SelectedIndex > 0 ? all[category.SelectedIndex - 1].Id : null));
                },
                delete: existing is null ? null : () => editor.DeleteAsync(existing.Id),
                deleteQuestion: $"Подію «{existing?.Title}» та її нагадування буде видалено.");
        }
    }
}
