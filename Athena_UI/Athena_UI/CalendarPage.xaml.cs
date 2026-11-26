using System.Globalization;
using Athena_Core.Core;

namespace Athena_UI
{
    public sealed record EventRow(string Day, string Time, string Title, string Participants);

    public partial class CalendarPage : ContentPage
    {
        private const int DaysShown = 14;

        private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("uk-UA");

        private readonly ICalendarProvider _calendar;
        private readonly TimeProvider _clock;
        private readonly AppData _data;

        public CalendarPage(ICalendarProvider calendar, TimeProvider clock, AppData data)
        {
            InitializeComponent();
            _calendar = calendar;
            _clock = clock;
            _data = data;
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            await _data.EnsureReadyAsync();

            var today = _clock.GetLocalNow().DateTime.Date;
            var events = await _calendar.GetAsync(today, today.AddDays(DaysShown));
            Events.ItemsSource = events
                .Select(e => new EventRow(
                    e.Start.ToString("dddd, d MMMM", Culture),
                    $"{e.Start:HH:mm}–{e.End:HH:mm}",
                    e.Title,
                    string.Join(", ", e.Participants)))
                .ToList();
        }
    }
}
