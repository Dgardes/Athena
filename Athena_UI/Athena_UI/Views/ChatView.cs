using Athena_Core.Core;

namespace Athena_UI.Views
{
    public sealed class ChatView : ContentView, IScreen
    {
        private readonly AthenaAgent _agent;
        private readonly TimeProvider _clock;
        private readonly SettingsCommands _commands;
        private readonly VerticalStackLayout _messages = new() { Spacing = Ui.Space };
        private readonly Entry _input = Ui.Input("", "Напишіть, що зробити");
        private bool _busy;

        public ChatView(AthenaAgent agent, TimeProvider clock, SettingsCommands commands)
        {
            _agent = agent;
            _clock = clock;
            _commands = commands;
            _input.Completed += (_, _) => Send();

            var row = new Grid
            {
                ColumnSpacing = Ui.Space,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)]
            };
            row.Add(_input, 0);
            row.Add(Ui.Primary("Надіслати", Send), 1);

            var center = Ui.Panel(Ui.Stretch(0, new ScrollView { Content = _messages }, row));
            Content = new SideLayout(null, center, null);
        }

        public Task RefreshAsync() => Task.CompletedTask;

        public void AddNotice(string message) => _messages.Add(Ui.Muted(message, 13));

        private async void Send()
        {
            var text = _input.Text?.Trim();
            if (_busy || string.IsNullOrEmpty(text))
                return;

            _busy = true;
            _input.Text = "";
            _messages.Add(Ui.Text($"Ви: {text}"));
            try
            {
                var reply = await Task.Run(() => _commands.TryHandleAsync(text))
                    ?? (await Task.Run(() => _agent.HandleAsync(new UserRequest(text, _clock.GetLocalNow())))).Text;
                _messages.Add(Ui.Text(reply));
            }
            catch (LLMException ex)
            {
                AddNotice($"Помилка: {ex.Message}");
            }
            finally
            {
                _busy = false;
            }
        }
    }
}
