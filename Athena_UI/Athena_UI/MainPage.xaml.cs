using Athena_Core.Core;
using Athena_Core.Modules.Calendar;
using Athena_UI.Views;

namespace Athena_UI
{
    public partial class MainPage : ContentPage
    {
        private static readonly (Tab Tab, string Title)[] Tabs =
        [
            (Tab.Chat, "Чат"),
            (Tab.Calendar, "Календар"),
            (Tab.People, "Люди"),
            (Tab.Settings, "Налаштування")
        ];

        private readonly Navigator _navigator;
        private readonly Dialogs _dialogs;
        private readonly AppData _data;
        private readonly ThemeService _theme;
        private readonly MemorySwitch _memory;
        private readonly IReminderMonitor _reminders;
        private readonly TaskCleanup _cleanup;
        private readonly ChatService _service;
        private readonly Dictionary<Tab, View> _screens;
        private readonly Dictionary<Tab, Button> _tabButtons = [];
        private readonly ContentView _content = new();
        private readonly Button _back;
        private readonly Button _forward;
        private bool _started;

        public MainPage(
            Navigator navigator,
            Dialogs dialogs,
            AppData data,
            ThemeService theme,
            MemorySwitch memory,
            IReminderMonitor reminders,
            UiNotificationService notifications,
            ChatView chat,
            CalendarPage calendar,
            PeoplePage people,
            SettingsView settings,
            TaskCleanup cleanup,
            ChatService service)
        {
            InitializeComponent();
            _cleanup = cleanup;
            _service = service;
            _navigator = navigator;
            _dialogs = dialogs;
            _data = data;
            _theme = theme;
            _memory = memory;
            _reminders = reminders;
            _screens = new() { [Tab.Chat] = chat, [Tab.Calendar] = calendar, [Tab.People] = people, [Tab.Settings] = settings };
            this.Themed(BackgroundColorProperty, Colour.Background);

            _back = Ui.IconButton(Glyph.Back, "Назад", GoBack);
            _forward = Ui.IconButton(Glyph.Forward, "Вперед", GoForward);
            TitleBar = CreateTitleBar();

            var tabs = new HorizontalStackLayout { Spacing = Ui.Space };
            foreach (var (tab, title) in Tabs)
            {
                var button = Ui.Quiet(title, () => Navigate(() => _navigator.Go(tab)));
                button.MinimumWidthRequest = 128;
                _tabButtons[tab] = button;
                tabs.Add(button);
            }

            var bar = Ui.Panel(tabs, Ui.Space);
            bar.HorizontalOptions = LayoutOptions.Center;

            var frame = Ui.Stretch(1, bar, _content);
            frame.Padding = 16;
            frame.RowSpacing = 16;

            var overlay = new Grid();
            _dialogs.Attach(overlay);
            Content = new Grid { Children = { frame, overlay } };

            _navigator.Changed += ShowCurrent;
            notifications.Received += async message =>
            {
                chat.AddNotice(message);
                await DisplayAlertAsync("Athena", message, "Гаразд");
            };
        }

        /// <summary>Window title bar; "Назад" and "Вперед" sit next to the minimize and close buttons.</summary>
        public TitleBar TitleBar { get; }

        /// <summary>Also used by the side buttons of the mouse.</summary>
        public void GoBack() => Navigate(_navigator.Back);

        public void GoForward() => Navigate(_navigator.Forward);

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            if (_started)
                return;

            _started = true;
            await _data.EnsureReadyAsync();
            await _theme.LoadAsync();
            await _memory.LoadAsync();
            await _cleanup.RunAsync();
            await _service.BriefAsync();
            ShowCurrent();

            var timer = Dispatcher.CreateTimer();
            timer.Interval = TimeSpan.FromSeconds(20);
            timer.Tick += async (_, _) =>
            {
                await _reminders.DeliverDueAsync();
                // The screen must not be rebuilt under an open dialog.
                if (!_dialogs.IsOpen && await _cleanup.RunAsync() > 0)
                    ShowCurrent();
            };
            timer.Start();
        }

        private TitleBar CreateTitleBar()
        {
            var buttons = Ui.Row(0, _back, _forward);
            buttons.VerticalOptions = LayoutOptions.Center;
            var bar = new TitleBar { Title = "Athena", HeightRequest = 40, TrailingContent = buttons };
            bar.Themed(VisualElement.BackgroundColorProperty, Colour.Background);
            bar.Themed(TitleBar.ForegroundColorProperty, Colour.Text);
            return bar;
        }

        private void Navigate(Action move)
        {
            // A dialog belongs to the screen under it.
            if (!_dialogs.IsOpen)
                move();
        }

        private async void ShowCurrent()
        {
            var current = _navigator.Current;
            foreach (var (tab, button) in _tabButtons)
            {
                var selected = tab == current;
                button.Themed(Button.TextColorProperty, selected ? Colour.OnAccent : Colour.Muted);
                button.Themed(BackgroundColorProperty, selected ? Colour.Accent : Colour.None);
                SemanticProperties.SetHint(button, selected ? "вибрана вкладка" : "");
            }

            _back.IsEnabled = _navigator.CanGoBack;
            _forward.IsEnabled = _navigator.CanGoForward;
            _content.Content = _screens[current];
            await ((IScreen)_screens[current]).RefreshAsync();
        }
    }
}
