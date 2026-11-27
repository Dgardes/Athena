using System.Globalization;
using Athena_Core.Core;

namespace Athena_UI
{
    public partial class CalendarPage : ContentView, IScreen
    {
        private const int DaysShown = 14;

        private static readonly CultureInfo Culture = CultureInfo.GetCultureInfo("uk-UA");

        private readonly ICalendarProvider _calendar;
        private readonly TimeProvider _clock;

        public CalendarPage(ICalendarProvider calendar, TimeProvider clock)
        {
            InitializeComponent();
            _calendar = calendar;
            _clock = clock;
        }

        public async Task RefreshAsync()
        {
            var today = _clock.GetLocalNow().DateTime.Date;
            var events = await _calendar.GetAsync(today, today.AddDays(DaysShown));
            var list = Ui.Column(Ui.Space);
            foreach (var e in events)
                list.Add(Ui.Text($"{e.Start.ToString("ddd, d MMMM HH:mm", Culture)}–{e.End:HH:mm}  {e.Title}"));
            Content = Ui.Panel(new ScrollView { Content = list });
        }
    }
}
