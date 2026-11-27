using System.Collections.ObjectModel;
using Athena_Core.Core;

namespace Athena_UI
{
    public sealed record ChatLine(string Text, string Details, LayoutOptions Alignment, Color Background)
    {
        public bool HasDetails => Details.Length > 0;

        /// <summary>Change-log entry this message can undo.</summary>
        public string? ChangeId { get; init; }

        public bool CanUndo => ChangeId is not null;

        public static ChatLine FromUser(string text) => new(text, "", LayoutOptions.End, Color.FromArgb("#DFD8F7"));

        public static ChatLine FromAssistant(string text, string details = "") =>
            new(text, details, LayoutOptions.Start, Color.FromArgb("#EEEEEE"));

        public static ChatLine Notice(string text) => new(text, "", LayoutOptions.Center, Color.FromArgb("#FFF1C2"));
    }

    public partial class MainPage : ContentPage
    {
        private readonly ObservableCollection<ChatLine> _lines = [];
        private readonly AthenaAgent _agent;
        private readonly SessionManager _session;
        private readonly TimeProvider _clock;
        private readonly AppData _data;
        private readonly IReminderMonitor _reminders;
        private readonly SettingsCommands _commands;
        private bool _busy;
        private bool _watching;

        public MainPage(
            AthenaAgent agent,
            SessionManager session,
            ILLMProvider llm,
            TimeProvider clock,
            AppData data,
            IReminderMonitor reminders,
            SettingsCommands commands,
            UiNotificationService notifications)
        {
            InitializeComponent();
            _commands = commands;
            _agent = agent;
            _session = session;
            _clock = clock;
            _data = data;
            _reminders = reminders;

            Messages.ItemsSource = _lines;
            StatusLabel.Text = $"{llm.ModelName} · пам'ять увімкнена";
            notifications.Received += async message =>
            {
                _lines.Add(ChatLine.Notice(message));
                await DisplayAlertAsync("Athena", message, "Гаразд");
            };
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            await _data.EnsureReadyAsync();
            if (_watching)
                return;

            _watching = true;
            var timer = Dispatcher.CreateTimer();
            timer.Interval = TimeSpan.FromSeconds(20);
            timer.Tick += async (_, _) => await _reminders.DeliverDueAsync();
            timer.Start();
        }

        private async void OnSendClicked(object? sender, EventArgs e)
        {
            var text = Input.Text?.Trim();
            if (_busy || string.IsNullOrEmpty(text))
                return;

            SetBusy(true);
            Input.Text = "";
            _lines.Add(ChatLine.FromUser(text));
            try
            {
                await _data.EnsureReadyAsync();
                if (await Task.Run(() => _commands.TryHandleAsync(text)) is { } reply)
                {
                    _lines.Add(ChatLine.FromAssistant(reply));
                    return;
                }

                var response = await Task.Run(() => _agent.HandleAsync(new UserRequest(text, _clock.GetLocalNow())));
                var actions = string.Join(", ", response.ToolInvocations.Select(t => t.Success ? t.ToolName : $"{t.ToolName} (помилка)"));
                var details = actions.Length > 0 ? $"дії: {actions}" : "";
                _lines.Add(ChatLine.FromAssistant(response.Text, details) with { ChangeId = response.ChangeId });
            }
            catch (LLMException ex)
            {
                var done = ex.ChangeId is null ? "" : $"\nДо збою вже виконано: {string.Join("; ", ex.Performed)}";
                _lines.Add(ChatLine.Notice($"Помилка: {ex.Message}{done}") with { ChangeId = ex.ChangeId });
            }
            finally
            {
                SetBusy(false);
            }
        }

        private async void OnUndoClicked(object? sender, EventArgs e)
        {
            if (_busy || sender is not Button { BindingContext: ChatLine { ChangeId: { } changeId } line })
                return;

            SetBusy(true);
            try
            {
                var result = await Task.Run(() => _agent.UndoAsync(changeId));
                // A refused undo keeps the button: it may work after newer changes are undone.
                if (result.Success)
                    Replace(line, line with { ChangeId = null });
                _lines.Add(ChatLine.Notice(result.Message));
            }
            finally
            {
                SetBusy(false);
            }
        }

        private void Replace(ChatLine line, ChatLine updated)
        {
            var index = _lines.IndexOf(line);
            if (index >= 0)
                _lines[index] = updated;
        }

        private void OnResetClicked(object? sender, EventArgs e)
        {
            if (_busy)
                return;

            _session.Reset();
            _lines.Clear();
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            SendButton.IsEnabled = !busy;
            Busy.IsVisible = busy;
            Busy.IsRunning = busy;
        }
    }
}
