using System.Globalization;
using Athena_Core.Core;
using Athena_Core.Modules.Calendar;
using Athena_UI.Logic;
using Athena_UI.Views;
using Microsoft.Maui.Layouts;

namespace Athena_UI
{
    /// <summary>A week as a grid of seven days; the month, the filter and reminders on the right.</summary>
    public partial class CalendarPage : ContentView, IScreen
    {
        private const double HourHeight = 48;
        private const double TimeColumn = 48;
        private const double HourLabelHeight = 16;
        private const double ScrollBarRoom = 12;

        /// <summary>Room for the side panel's scroll bar at its full width (with the mouse over it).</summary>
        private const double SideScrollBarRoom = 20;
        private const int FirstVisibleHour = 7;
        private const int RemindersShown = 6;
        private const string NoCategory = "";

        private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("uk-UA");

        private readonly ICalendarProvider _calendar;
        private readonly ICategoryStore _categories;
        private readonly IReminderMonitor _reminders;
        private readonly EventEditor _editor;
        private readonly TimeProvider _clock;

        private readonly Label _title = Ui.Heading("");
        private readonly Grid _headers = Week();
        private readonly Grid _hours = Week();
        private readonly ScrollView _scroll;
        private readonly Label _monthTitle = Ui.Heading("");
        private readonly Grid _month = new() { ColumnSpacing = 2, RowSpacing = 2 };
        private readonly VerticalStackLayout _filter = new() { Spacing = 0 };
        private readonly VerticalStackLayout _upcoming = new() { Spacing = Ui.Space };
        private readonly HashSet<string> _hidden = [];
        private readonly List<(View Label, double Top)> _hourLabels = [];

        private DateTime _week;
        private DateTime _shownMonth;
        private bool _scrolled;
        private int _version;

        public CalendarPage(
            ICalendarProvider calendar,
            ICategoryStore categories,
            IReminderMonitor reminders,
            EventEditor editor,
            TimeProvider clock)
        {
            InitializeComponent();
            _calendar = calendar;
            _categories = categories;
            _reminders = reminders;
            _editor = editor;
            _clock = clock;
            _week = WeekLayout.MondayOf(Today);
            _shownMonth = new DateTime(Today.Year, Today.Month, 1);

            var bar = Ui.Row(Ui.Space,
                Ui.IconButton(Glyph.ChevronLeft, "Попередній тиждень", () => ShowWeek(_week.AddDays(-7))),
                Ui.IconButton(Glyph.ChevronRight, "Наступний тиждень", () => ShowWeek(_week.AddDays(7))),
                Ui.Secondary("Сьогодні", () => ShowWeek(Today)),
                _title);
            _title.VerticalOptions = LayoutOptions.Center;

            _scroll = new ScrollView { Content = _hours };
            _scroll.Scrolled += (_, e) => KeepHourLabelsWhole(e.ScrollY);
            var center = Ui.Panel(Ui.Stretch(2, bar, _headers, _scroll));

            for (var i = 0; i < 7; i++)
                _month.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));

            var monthBar = new Grid
            {
                ColumnDefinitions =
                [
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Auto),
                    new ColumnDefinition(GridLength.Auto)
                ]
            };
            _monthTitle.VerticalOptions = LayoutOptions.Center;
            monthBar.Add(_monthTitle, 0);
            monthBar.Add(Ui.IconButton(Glyph.ChevronLeft, "Попередній місяць", () => ShowMonth(_shownMonth.AddMonths(-1))), 1);
            monthBar.Add(Ui.IconButton(Glyph.ChevronRight, "Наступний місяць", () => ShowMonth(_shownMonth.AddMonths(1))), 2);

            var sideContent = Ui.Column(16,
                monthBar,
                _month,
                Ui.Heading("Категорії"),
                _filter,
                Ui.Heading("Найближчі нагадування"),
                _upcoming);
            // The scroll bar lies over the right edge and widens under the mouse, so the content keeps clear of it.
            sideContent.Padding = new Thickness(0, 0, SideScrollBarRoom, 0);
            var right = new ScrollView { Content = sideContent };

            Content = new SideLayout(null, center, right);
        }

        private DateTime Today => _clock.GetLocalNow().DateTime.Date;

        public async Task RefreshAsync()
        {
            var version = ++_version;
            var week = _week;
            var month = _shownMonth;
            var gridStart = WeekLayout.MondayOf(month);

            var categories = await _categories.GetAllAsync();
            var events = await _calendar.GetAsync(week, week.AddDays(7));
            var monthEvents = await _calendar.GetAsync(gridStart, gridStart.AddDays(42));
            var reminders = await _reminders.GetActiveAsync();
            // A newer refresh has started meanwhile; its result is the one to show.
            if (version != _version)
                return;

            bool Shown(CalendarEvent e) => !_hidden.Contains(Key(e, categories));

            DrawWeek(week, events.Where(Shown).ToList(), categories);
            DrawMonth(month, gridStart, monthEvents.Where(Shown).ToList());
            DrawFilter(categories);
            DrawReminders(reminders);

            if (!_scrolled)
            {
                _scrolled = true;
                await Task.Delay(100);
                await _scroll.ScrollToAsync(0, FirstVisibleHour * HourHeight - 12, false);
            }
        }

        private static string Key(CalendarEvent e, IReadOnlyList<EventCategory> categories) =>
            categories.Any(c => c.Id == e.CategoryId) ? e.CategoryId! : NoCategory;

        private static Grid Week()
        {
            // The scroll bar lies over the right edge; headers keep the same room to stay aligned.
            var grid = new Grid { ColumnSpacing = 4, Padding = new Thickness(0, 0, ScrollBarRoom, 0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition(TimeColumn));
            for (var i = 0; i < 7; i++)
                grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            return grid;
        }

        private async void ShowWeek(DateTime day)
        {
            _week = WeekLayout.MondayOf(day);
            _shownMonth = new DateTime(day.Year, day.Month, 1);
            await RefreshAsync();
        }

        private async void ShowMonth(DateTime month)
        {
            _shownMonth = month;
            await RefreshAsync();
        }

        private void DrawWeek(DateTime week, List<CalendarEvent> events, IReadOnlyList<EventCategory> categories)
        {
            var end = week.AddDays(6);
            _title.Text = week.Month == end.Month
                ? $"{week.Day}–{end.ToString("d MMMM yyyy", Culture)}"
                : $"{week.ToString("d MMMM", Culture)} – {end.ToString("d MMMM yyyy", Culture)}";

            _headers.Clear();
            _hours.Clear();
            _hours.Add(HourLabels(), 0);
            for (var i = 0; i < 7; i++)
            {
                var day = week.AddDays(i);
                _headers.Add(Header(day), i + 1);
                _hours.Add(DayColumn(day, events, categories), i + 1);
            }
        }

        private View Header(DateTime day)
        {
            var today = day == Today;
            var name = Ui.Text($"{day.ToString("ddd", Culture)} {day.Day}", 13,
                today ? Colour.Accent : Colour.Muted, bold: today);
            name.HorizontalOptions = LayoutOptions.Center;
            var add = Ui.IconButton(Glyph.Add, $"Додати подію {day.ToString("d MMMM", Culture)}", async () =>
            {
                if (await _editor.AddAsync(day))
                    await RefreshAsync();
            });
            add.HorizontalOptions = LayoutOptions.Center;
            return Ui.Column(0, name, add);
        }

        private View HourLabels()
        {
            var labels = new AbsoluteLayout { HeightRequest = 24 * HourHeight };
            _hourLabels.Clear();
            for (var hour = 1; hour < 24; hour++)
            {
                var label = Ui.Muted($"{hour:00}:00", 11);
                var top = hour * HourHeight - HourLabelHeight / 2;
                AbsoluteLayout.SetLayoutBounds(label, new Rect(0, top, TimeColumn, HourLabelHeight));
                labels.Add(label);
                _hourLabels.Add((label, top));
            }

            KeepHourLabelsWhole(_scroll.ScrollY);
            return labels;
        }

        private void KeepHourLabelsWhole(double scrollTop)
        {
            foreach (var (label, top) in _hourLabels)
                label.TranslationY = WeekLayout.StickyShift(top, HourLabelHeight, scrollTop);
        }

        private View DayColumn(DateTime day, List<CalendarEvent> events, IReadOnlyList<EventCategory> categories)
        {
            var column = new AbsoluteLayout { HeightRequest = 24 * HourHeight };
            if (day == Today)
                column.Themed(VisualElement.BackgroundColorProperty, Colour.Raised);

            for (var hour = 0; hour < 24; hour++)
            {
                var line = new BoxView().Themed(BoxView.ColorProperty, Colour.Line);
                AbsoluteLayout.SetLayoutBounds(line, new Rect(0, hour * HourHeight, 1, 1));
                AbsoluteLayout.SetLayoutFlags(line, AbsoluteLayoutFlags.WidthProportional);
                column.Add(line);
            }

            foreach (var place in WeekLayout.Place(events, e => e.Start, e => e.End, day))
            {
                var height = Math.Max((place.EndHour - place.StartHour) * HourHeight - 2, 20);
                var block = Block(place.Item, categories, WeekLayout.FitsTwoLines(height));
                var width = 1.0 / place.Columns;
                var x = place.Columns == 1 ? 0 : (double)place.Column / (place.Columns - 1);
                AbsoluteLayout.SetLayoutBounds(block, new Rect(x, place.StartHour * HourHeight + 1, width, height));
                AbsoluteLayout.SetLayoutFlags(block,
                    AbsoluteLayoutFlags.XProportional | AbsoluteLayoutFlags.WidthProportional);
                column.Add(block);
            }

            return column;
        }

        private View Block(CalendarEvent calendarEvent, IReadOnlyList<EventCategory> categories, bool twoLines)
        {
            var name = TaskMarks.Title(calendarEvent);
            var title = Ui.Text(twoLines ? name : $"{calendarEvent.Start:HH:mm} · {name}", 12, bold: true);
            // A short block has room for one line of the title only, so that the time stays visible.
            if (calendarEvent.End - calendarEvent.Start <= TimeSpan.FromMinutes(75))
                title.LineBreakMode = LineBreakMode.TailTruncation;
            var time = Ui.Muted($"{calendarEvent.Start:HH:mm}–{calendarEvent.End:HH:mm}", 11);
            time.IsVisible = twoLines;
            var block = Ui.Card(Ui.Column(0, title, time), radius: 8, padding: 4);
            if (!twoLines)
                block.Padding = new Thickness(4, 1);
            if (CategoryColours.Of(calendarEvent.CategoryId, categories) is { } colours)
            {
                block.RemoveDynamicResource(VisualElement.BackgroundColorProperty);
                block.BackgroundColor = colours.Background;
                foreach (var label in new[] { title, time })
                {
                    label.RemoveDynamicResource(Label.TextColorProperty);
                    label.TextColor = colours.Text;
                }
            }
            else
            {
                block.Themed(Border.StrokeProperty, Colour.Accent2);
                block.StrokeThickness = 1;
            }

            TaskMarks.Dim(calendarEvent, block, title);
            block.OnTap(async () =>
            {
                if (await _editor.EditAsync(calendarEvent))
                    await RefreshAsync();
            });
            var state = TaskMarks.Describe(calendarEvent);
            var description = $"Подія {calendarEvent.Title}, {calendarEvent.Start.ToString("d MMMM HH:mm", Culture)}{state}";
            SemanticProperties.SetDescription(block, description);
            ToolTipProperties.SetText(block,
                $"{calendarEvent.Title}\n{calendarEvent.Start:HH:mm}–{calendarEvent.End:HH:mm}{state}");
            return block;
        }

        private void DrawMonth(DateTime month, DateTime gridStart, List<CalendarEvent> events)
        {
            // The month name on its own is in the nominative case; inside a date it is not.
            _monthTitle.Text = $"{Culture.TextInfo.ToTitleCase(Culture.DateTimeFormat.MonthNames[month.Month - 1])} {month.Year}";
            _month.Clear();
            for (var i = 0; i < 7; i++)
            {
                var name = Ui.Muted(gridStart.AddDays(i).ToString("ddd", Culture), 11);
                name.HorizontalOptions = LayoutOptions.Center;
                _month.Add(name, i, 0);
            }

            for (var i = 0; i < 42; i++)
            {
                var day = gridStart.AddDays(i);
                var busy = events.Any(e => e.Start < day.AddDays(1) && e.End > day);
                var selected = WeekLayout.MondayOf(day) == _week;
                var button = Ui.Quiet($"{day.Day}\n{(busy ? "•" : " ")}", () => ShowWeek(day));
                button.FontSize = 11;
                button.Padding = new Thickness(0);
                button.MinimumWidthRequest = 0;
                button.HeightRequest = 36;
                button.LineBreakMode = LineBreakMode.WordWrap;
                button.CornerRadius = 8;
                button.Themed(Button.TextColorProperty, day.Month == month.Month ? Colour.Text : Colour.Muted);

                // The chosen week is outlined day by day, today is filled.
                if (selected)
                {
                    button.BorderWidth = 1;
                    button.Themed(Button.BorderColorProperty, Colour.Accent);
                }

                if (day == Today)
                {
                    button.Themed(VisualElement.BackgroundColorProperty, Colour.Accent);
                    button.Themed(Button.TextColorProperty, Colour.OnAccent);
                }

                SemanticProperties.SetDescription(button,
                    $"{day.ToString("d MMMM", Culture)}{(busy ? ", є події" : "")}");
                _month.Add(button, i % 7, i / 7 + 1);
            }

            while (_month.RowDefinitions.Count < 7)
                _month.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        }

        private void DrawFilter(IReadOnlyList<EventCategory> categories)
        {
            _filter.Clear();
            foreach (var category in categories)
                _filter.Add(FilterRow(category.Id, category.Name, CategoryColours.Swatch(category.Color)));
            _filter.Add(FilterRow(NoCategory, "Без категорії", CategoryColours.Swatch("#808080")));
        }

        private View FilterRow(string key, string name, View swatch)
        {
            var box = new CheckBox { IsChecked = !_hidden.Contains(key), MinimumWidthRequest = 32, WidthRequest = 32 }
                .Themed(CheckBox.ColorProperty, Colour.Accent);
            SemanticProperties.SetDescription(box, name);
            box.CheckedChanged += async (_, e) =>
            {
                if (e.Value)
                    _hidden.Remove(key);
                else
                    _hidden.Add(key);
                await RefreshAsync();
            };

            var label = Ui.Text(name, 13);
            label.VerticalOptions = LayoutOptions.Center;
            return Ui.Row(Ui.Space, box, swatch, label);
        }

        private void DrawReminders(IReadOnlyList<Reminder> reminders)
        {
            _upcoming.Clear();
            var now = _clock.GetLocalNow().DateTime;
            var next = reminders.Where(r => r.At >= now).OrderBy(r => r.At).Take(RemindersShown).ToList();
            if (next.Count == 0)
                _upcoming.Add(Ui.Muted("Нагадувань немає", 13));
            foreach (var reminder in next)
                _upcoming.Add(Ui.Column(0,
                    Ui.Muted(reminder.At.ToString("ddd d MMMM, HH:mm", Culture)),
                    Ui.Text(reminder.Text, 13)));
        }
    }
}
