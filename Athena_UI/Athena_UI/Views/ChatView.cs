using Athena_Core.Core;
using Microsoft.Maui.Controls.Shapes;

namespace Athena_UI.Views
{
    public sealed class ChatView : ContentView, IScreen
    {
        private static readonly string[] Examples =
        [
            "Що в мене сьогодні в розкладі?",
            "Признач зустріч із Вадимом цього тижня",
            "Нагадай завтра о 9:00 написати Олені",
            "Що ти про мене знаєш?"
        ];

        private readonly ChatService _chat;
        private readonly ChatSessionStore _store;
        private readonly Dialogs _dialogs;
        private readonly DayPanel _day;
        private readonly QuickSettings _quick;
        private readonly VerticalStackLayout _sessions = new() { Spacing = 4 };
        private readonly VerticalStackLayout _messages = new() { Spacing = Ui.Space, Padding = new Thickness(0, 0, 8, 0) };
        private readonly ScrollView _scroll;
        private readonly Editor _input;
        private readonly Button _send;
        private readonly HashSet<ChatEntry> _expanded = new(ReferenceEqualityComparer.Instance);
        private bool _busy;
        private bool _waiting;

        public ChatView(ChatService chat, ChatSessionStore store, Dialogs dialogs, DayPanel day, QuickSettings quick)
        {
            _quick = quick;
            _chat = chat;
            _store = store;
            _dialogs = dialogs;
            _day = day;
            _chat.Changed += () => MainThread.BeginInvokeOnMainThread(Render);

            var start = Ui.Primary("Нова розмова", StartNew);
            var left = Ui.Stretch(1, start, new ScrollView { Content = _sessions }, _quick);

            _scroll = new ScrollView { Content = _messages };
            _input = ChatInput.Create(Send);
            _send = Ui.IconButton(Glyph.Send, "Надіслати", Send, Colour.Accent);
            var microphone = Ui.IconButton(Glyph.Microphone, "Голосове введення (згодом)", () => { });
            microphone.IsEnabled = false;

            var entry = new Grid
            {
                ColumnSpacing = Ui.Space,
                ColumnDefinitions =
                [
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Auto),
                    new ColumnDefinition(GridLength.Auto)
                ]
            };
            _send.VerticalOptions = LayoutOptions.End;
            microphone.VerticalOptions = LayoutOptions.End;
            entry.Add(_input, 0);
            entry.Add(_send, 1);
            entry.Add(microphone, 2);

            var center = Ui.Panel(Ui.Stretch(0, _scroll, entry));
            Content = new SideLayout(left, center, _day);
        }

        public async Task RefreshAsync()
        {
            Render();
            await RefreshSidesAsync();
        }

        /// <summary>Reminders and other messages of the program; shown, not stored.</summary>
        public void AddNotice(string message)
        {
            _messages.Add(Notice(Ui.Text(message, 13)));
            ScrollToEnd();
        }

        private async Task RefreshSidesAsync()
        {
            var sessions = await _store.ListAsync();
            _sessions.Clear();
            var pinnedShown = false;
            var othersShown = false;
            foreach (var session in sessions)
            {
                if (session.Pinned && !pinnedShown)
                {
                    _sessions.Add(Ui.Muted("Закріплені"));
                    pinnedShown = true;
                }
                else if (!session.Pinned && !othersShown)
                {
                    _sessions.Add(Ui.Muted(pinnedShown ? "Інші" : "Розмови"));
                    othersShown = true;
                }

                _sessions.Add(SessionRow(session));
            }

            await _quick.RefreshAsync();
            await _day.RefreshAsync();
        }

        private View SessionRow(ChatSession session)
        {
            var open = Ui.Quiet(session.Title, () => Open(session.Id));
            open.LineBreakMode = LineBreakMode.TailTruncation;
            open.HorizontalOptions = LayoutOptions.Fill;
            open.Padding = new Thickness(8, 4);
            if (session.Id == _chat.SessionId)
            {
                open.Themed(VisualElement.BackgroundColorProperty, Colour.Raised);
                open.Themed(Button.TextColorProperty, Colour.Text);
            }

            var pin = Ui.IconButton(
                session.Pinned ? Glyph.Unpin : Glyph.Pin,
                $"{(session.Pinned ? "Відкріпити" : "Закріпити")}: {session.Title}",
                async () =>
                {
                    if (_busy)
                        return;

                    await _store.SetPinnedAsync(session.Id, !session.Pinned);
                    await RefreshSidesAsync();
                },
                session.Pinned ? Colour.Accent : Colour.Muted);

            var delete = Ui.IconButton(Glyph.Delete, $"Видалити розмову: {session.Title}", async () =>
            {
                if (_busy || !await _dialogs.ConfirmAsync("Видалити розмову?", $"«{session.Title}»", "Так, видалити"))
                    return;

                await _chat.DeleteAsync(session.Id);
                await RefreshAsync();
            });

            var row = new Grid
            {
                ColumnDefinitions =
                [
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Auto),
                    new ColumnDefinition(GridLength.Auto)
                ]
            };
            row.Add(open, 0);
            row.Add(pin, 1);
            row.Add(delete, 2);
            return row;
        }

        private async void StartNew()
        {
            if (_busy)
                return;

            _chat.StartNew();
            await RefreshAsync();
            _input.Focus();
        }

        private async void Open(string id)
        {
            if (_busy)
                return;

            await _chat.OpenAsync(id);
            await RefreshAsync();
        }

        private void Send()
        {
            var text = ChatInput.Normalize(_input.Text);
            if (_busy || text.Length == 0)
                return;

            _input.Text = "";
            Run(() => _chat.SendAsync(text));
        }

        /// <summary>One action of the chat service at a time, with the waiting indicator.</summary>
        private async void Run(Func<Task> action, Action? then = null)
        {
            if (_busy)
                return;

            _busy = true;
            _send.IsEnabled = false;
            try
            {
                var work = Task.Run(action);
                // Quick actions finish before the indicator would only flicker.
                if (await Task.WhenAny(work, Task.Delay(150)) != work)
                {
                    _waiting = true;
                    Render();
                }

                await work;
            }
            catch (Exception ex)
            {
                _waiting = false;
                Render();
                AddNotice($"Не вдалося: {ex.Message}");
                return;
            }
            finally
            {
                _busy = false;
                _waiting = false;
                _send.IsEnabled = true;
            }

            await RefreshAsync();
            then?.Invoke();
        }

        private static View Waiting()
        {
            var indicator = new ActivityIndicator { IsRunning = true, WidthRequest = 16, HeightRequest = 16 };
            var waiting = Ui.Card(Ui.Row(Ui.Space, indicator, Ui.Muted("Athena думає…", 13)), padding: 12);
            waiting.HorizontalOptions = LayoutOptions.Start;
            return waiting;
        }

        private void Render()
        {
            _messages.Clear();
            // A copy: the service may add to the list while a request is still running.
            var entries = _chat.Entries.ToList();
            if (entries.Count == 0)
            {
                _messages.Add(Welcome());
                return;
            }

            foreach (var entry in entries)
                _messages.Add(Bubble(entry, last: ReferenceEquals(entry, entries[^1])));
            if (_waiting)
                _messages.Add(Waiting());
            ScrollToEnd();
        }

        private View Welcome()
        {
            var welcome = Ui.Column(Ui.Space,
                Ui.Text("Вітаю! Я Athena.", 24, bold: true),
                Ui.Muted("Допоможу з календарем, нагадуваннями та людьми. Наприклад:", 14));
            foreach (var example in Examples)
            {
                var button = Ui.Secondary(example, () =>
                {
                    _input.Text = "";
                    Run(() => _chat.SendAsync(example));
                });
                button.HorizontalOptions = LayoutOptions.Center;
                welcome.Add(button);
            }

            foreach (var label in welcome.Children.OfType<Label>())
                label.HorizontalTextAlignment = TextAlignment.Center;
            welcome.Padding = new Thickness(0, 64, 0, 0);
            return welcome;
        }

        private View Bubble(ChatEntry entry, bool last)
        {
            var user = entry.Kind == ChatEntryKind.User;
            var content = new VerticalStackLayout { Spacing = Ui.Space };
            if (entry.Text.Length > 0)
                content.Add(Ui.Text(entry.Text, 14, user ? Colour.OnAccent : Colour.Text));

            if (entry.Choices is { } choices)
                AddChoices(content, entry, choices);

            var buttons = new HorizontalStackLayout { Spacing = Ui.Space };
            if (last && _chat.ProposalId is not null)
            {
                buttons.Add(Ui.Primary("Так", () => Run(() => _chat.ConfirmAsync(true))));
                buttons.Add(Ui.Secondary("Ні", () => Run(() => _chat.ConfirmAsync(false))));
            }

            if (entry.ChangeId is not null)
                buttons.Add(Ui.Secondary("Скасувати", () => Run(() => _chat.UndoAsync(entry))));
            if (entry.RetryText is not null && last)
                buttons.Add(Ui.Primary("Повторити", () => Run(() => _chat.RetryAsync(entry))));
            if (buttons.Count > 0)
                content.Add(buttons);

            if (entry.Details is not null)
                AddDetails(content, entry);

            if (entry.Kind == ChatEntryKind.Notice)
                return Notice(content);

            var bubble = Ui.Card(content, user ? Colour.Accent : Colour.Raised, radius: 16, padding: 12);
            bubble.HorizontalOptions = user ? LayoutOptions.End : LayoutOptions.Start;
            bubble.MaximumWidthRequest = 560;
            return bubble;
        }

        /// <summary>Buttons offered by a message, a few to a row.</summary>
        private void AddChoices(VerticalStackLayout content, ChatEntry entry, List<ChatChoice> choices)
        {
            const int PerRow = 3;
            foreach (var row in choices.Chunk(PerRow))
            {
                var line = new HorizontalStackLayout { Spacing = Ui.Space };
                foreach (var choice in row)
                {
                    var button = Ui.Secondary(choice.Title, () => Choose(entry, choice));
                    button.Themed(VisualElement.BackgroundColorProperty, Colour.Panel);
                    SemanticProperties.SetDescription(button, $"{choice.Title}: {entry.Text}");
                    line.Add(button);
                }

                content.Add(line);
            }
        }

        private void Choose(ChatEntry entry, ChatChoice choice)
        {
            string? draft = null;
            Run(async () => draft = await _chat.ChooseAsync(entry, choice), () =>
            {
                if (draft is null)
                    return;

                _input.Text = draft;
                _input.Focus();
                _input.CursorPosition = draft.Length;
            });
        }

        private void AddDetails(VerticalStackLayout content, ChatEntry entry)
        {
            var text = Ui.Muted(entry.Details!, 11);
            text.IsVisible = _expanded.Contains(entry);
            Button toggle = null!;
            toggle = Ui.Quiet(text.IsVisible ? "Деталі ▴" : "Деталі ▾", () =>
            {
                text.IsVisible = !text.IsVisible;
                if (!_expanded.Remove(entry))
                    _expanded.Add(entry);
                toggle.Text = text.IsVisible ? "Деталі ▴" : "Деталі ▾";
            });
            toggle.FontSize = 11;
            toggle.Padding = new Thickness(0);
            toggle.MinimumHeightRequest = 16;
            toggle.HeightRequest = 20;
            toggle.HorizontalOptions = LayoutOptions.Start;
            content.Add(toggle);
            content.Add(text);
        }

        private static View Notice(View content)
        {
            var notice = Ui.Card(content, Colour.Panel, radius: 12, padding: 12);
            notice.Themed(Border.StrokeProperty, Colour.Line);
            notice.StrokeThickness = 1;
            notice.StrokeShape = new RoundRectangle { CornerRadius = 12 };
            notice.HorizontalOptions = LayoutOptions.Center;
            notice.MaximumWidthRequest = 560;
            return notice;
        }

        private async void ScrollToEnd()
        {
            // The new content is measured on the next layout pass.
            await Task.Delay(50);
            await _scroll.ScrollToAsync(0, _messages.Height, false);
        }
    }
}
