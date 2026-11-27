using System.Globalization;
using Athena_Core.Core;

namespace Athena_UI.Views
{
    /// <summary>The right panel of the chat and people tabs: the schedule of one day and the choice of the day.</summary>
    public sealed class DayPanel : ContentView
    {
        private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("uk-UA");

        private readonly ICalendarProvider _calendar;
        private readonly TimeProvider _clock;
        private readonly EventEditor _editor;
        private readonly Label _title = Ui.Heading("");
        private readonly VerticalStackLayout _events = new() { Spacing = Ui.Space };
        private readonly Grid _days = new() { ColumnSpacing = 2 };
        private DateTime _day;

        public DayPanel(ICalendarProvider calendar, TimeProvider clock, EventEditor editor)
        {
            _calendar = calendar;
            _clock = clock;
            _editor = editor;
            _day = Today;

            var add = Ui.Secondary("+ Подія", async () =>
            {
                if (await _editor.AddAsync(_day))
                    await RefreshAsync();
            });

            var weeks = new Grid
            {
                ColumnDefinitions =
                [
                    new ColumnDefinition(GridLength.Auto),
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Auto)
                ]
            };
            weeks.Add(Ui.IconButton(Glyph.ChevronLeft, "Попередній тиждень", () => Select(_day.AddDays(-7))), 0);
            var today = Ui.Quiet("Сьогодні", () => Select(Today));
            today.HorizontalOptions = LayoutOptions.Center;
            weeks.Add(today, 1);
            weeks.Add(Ui.IconButton(Glyph.ChevronRight, "Наступний тиждень", () => Select(_day.AddDays(7))), 2);

            for (var i = 0; i < 7; i++)
                _days.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));

            Content = Ui.Stretch(1,
                _title,
                new ScrollView { Content = _events },
                add,
                weeks,
                _days);
        }

        private DateTime Today => _clock.GetLocalNow().DateTime.Date;

        public async Task RefreshAsync()
        {
            var day = _day;
            var events = await _calendar.GetAsync(day, day.AddDays(1));
            // Another day may have been chosen while this one was being read.
            if (day != _day)
                return;

            _title.Text = day.ToString("dddd, d MMMM", Culture);
            _events.Clear();
            if (events.Count == 0)
                _events.Add(Ui.Muted("Подій немає", 13));
            foreach (var calendarEvent in events)
                _events.Add(Card(calendarEvent));

            DrawDays();
        }

        private View Card(CalendarEvent calendarEvent)
        {
            var text = Ui.Column(2,
                Ui.Muted($"{calendarEvent.Start:HH:mm}–{calendarEvent.End:HH:mm}"),
                Ui.Text(calendarEvent.Title, 13, bold: true));
            if (calendarEvent.Participants.Count > 0)
                text.Add(Ui.Muted(string.Join(", ", calendarEvent.Participants)));

            var card = Ui.Card(text, radius: 12, padding: 12);
            card.OnTap(async () =>
            {
                if (await _editor.EditAsync(calendarEvent))
                    await RefreshAsync();
            });
            SemanticProperties.SetDescription(card, $"Подія {calendarEvent.Title}");
            return card;
        }

        private void DrawDays()
        {
            var monday = _day.AddDays(-(((int)_day.DayOfWeek + 6) % 7));
            _days.Clear();
            for (var i = 0; i < 7; i++)
            {
                var day = monday.AddDays(i);
                var button = Ui.Quiet($"{day.ToString("ddd", Culture)}\n{day.Day}", () => Select(day));
                button.Padding = new Thickness(0, 4);
                button.FontSize = 11;
                button.MinimumWidthRequest = 0;
                button.LineBreakMode = LineBreakMode.WordWrap;
                if (day == _day)
                {
                    button.Themed(VisualElement.BackgroundColorProperty, Colour.Accent);
                    button.Themed(Button.TextColorProperty, Colour.OnAccent);
                }
                else if (day == Today)
                {
                    button.Themed(Button.TextColorProperty, Colour.Accent);
                }

                SemanticProperties.SetDescription(button, day.ToString("d MMMM", Culture));
                _days.Add(button, i);
            }
        }

        private async void Select(DateTime day)
        {
            _day = day;
            await RefreshAsync();
        }
    }
}
