using Athena_Core.Core;
using Athena_Core.Modules.Calendar;

namespace Athena_UI.Views
{
    /// <summary>How priority and "done" look on an event block or card.</summary>
    public static class TaskMarks
    {
        public static string Title(CalendarEvent e)
        {
            var mark = e.Done ? "✓ " : e.Priority switch
            {
                TaskPriority.High => "▲ ",
                TaskPriority.Low => "▽ ",
                _ => ""
            };
            return mark + e.Title;
        }

        /// <summary>What the marks mean, for the tooltip and screen readers.</summary>
        public static string Describe(CalendarEvent e)
        {
            var priority = e.Priority switch
            {
                TaskPriority.High => ", високий пріоритет",
                TaskPriority.Low => ", низький пріоритет",
                _ => ""
            };
            return e.Done ? $"{priority}, готово" : priority;
        }

        public static void Dim(CalendarEvent e, View block, Label title)
        {
            if (!e.Done)
                return;

            block.Opacity = 0.5;
            title.TextDecorations = TextDecorations.Strikethrough;
        }
    }

    /// <summary>The two "delete by itself" settings.</summary>
    public sealed class TaskSettingsSection(ITaskSettings settings, TaskCleanup cleanup, Dialogs dialogs)
    {
        private static readonly (AutoDelete Value, string Title)[] Choices =
        [
            (AutoDelete.Never, "Ніколи"),
            (AutoDelete.Hour, "Через годину"),
            (AutoDelete.Day, "Через день"),
            (AutoDelete.ThreeDays, "Через 3 дні"),
            (AutoDelete.Week, "Через тиждень")
        ];

        /// <param name="line">How the settings screen lays out a caption and its control.</param>
        public async Task<IReadOnlyList<View>> LinesAsync(Func<string, View, View> line)
        {
            var current = await settings.GetAsync();
            return
            [
                line("Видаляти прострочені невиконані",
                    Picker(current.Overdue, "Видаляти прострочені невиконані", (all, value) => all with { Overdue = value })),
                line("Видаляти виконані",
                    Picker(current.Done, "Видаляти виконані", (all, value) => all with { Done = value }))
            ];
        }

        private Picker Picker(
            AutoDelete current, string name, Func<TaskCleanupSettings, AutoDelete, TaskCleanupSettings> change)
        {
            var picker = new Picker { ItemsSource = Choices.Select(c => c.Title).ToList(), WidthRequest = 256 };
            picker.SelectedIndex = Array.FindIndex(Choices, c => c.Value == current);
            SemanticProperties.SetDescription(picker, name);
            var kept = picker.SelectedIndex;
            picker.SelectedIndexChanged += async (_, _) =>
            {
                var index = picker.SelectedIndex;
                if (index < 0 || index == kept)
                    return;

                var chosen = change(await settings.GetAsync(), Choices[index].Value);
                // Past events count at once, so the user is told how many would go right now.
                var due = await cleanup.DueAsync(chosen);
                if (due.Count > 0 && !await dialogs.ConfirmAsync(
                        "Видалити одразу?",
                        $"За цим налаштуванням одразу буде видалено подій: {due.Count}. Повернути їх не вийде.",
                        "Так, увімкнути"))
                {
                    picker.SelectedIndex = kept;
                    return;
                }

                kept = index;
                await settings.SetAsync(chosen);
                await cleanup.RunAsync();
            };
            return picker;
        }
    }
}
