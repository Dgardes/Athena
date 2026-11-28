using Microsoft.Maui.Controls.Shapes;

namespace Athena_UI
{
    /// <summary>
    /// Dialogs drawn above the window content. Every editor (person, event, user context)
    /// has the same shape: fields, then "Видалити" on the left and "Скасувати", "Зберегти" on the right.
    /// </summary>
    public sealed class Dialogs
    {
        /// <summary>StyleId of a field that handles Enter itself instead of saving the dialog.</summary>
        public const string OwnEnter = "own-enter";

        private Grid? _host;

        public bool IsOpen => _host?.Children.Count > 0;

        /// <summary>Closes the topmost dialog without saving, as "Скасувати" does.</summary>
        /// <returns>False when no dialog is open.</returns>
        public bool CloseTop()
        {
            if (_host?.Children.LastOrDefault() is not DialogLayer top)
                return false;

            top.Close();
            return true;
        }

        public void Attach(Grid host)
        {
            _host = host;
            host.IsVisible = false;
        }


        /// <param name="save">Returns an error text to keep the dialog open, or null when saved.</param>
        /// <param name="delete">Null hides the button; the user is asked to confirm first.</param>
        /// <returns>True when something was saved or deleted.</returns>
        public Task<bool> EditAsync(
            string title,
            View fields,
            Func<Task<string?>> save,
            Func<Task<string?>>? delete = null,
            string deleteQuestion = "")
        {
            var done = new TaskCompletionSource<bool>();
            var layer = new DialogLayer();
            var error = Ui.Text("", 12, Colour.Danger);
            error.IsVisible = false;
            var busy = false;

            async Task RunAsync(Func<Task<string?>> action)
            {
                if (busy)
                    return;

                busy = true;
                try
                {
                    var failure = await action();
                    if (failure is null)
                    {
                        Remove(layer);
                        done.TrySetResult(true);
                        return;
                    }

                    error.Text = failure;
                    error.IsVisible = true;
                }
                catch (Exception ex)
                {
                    error.Text = $"Не вдалося: {ex.Message}";
                    error.IsVisible = true;
                }
                finally
                {
                    busy = false;
                }
            }

            layer.Close = () =>
            {
                Remove(layer);
                done.TrySetResult(false);
            };

            var buttons = new Grid
            {
                ColumnSpacing = Ui.Space,
                ColumnDefinitions =
                [
                    new ColumnDefinition(GridLength.Auto),
                    new ColumnDefinition(GridLength.Star),
                    new ColumnDefinition(GridLength.Auto),
                    new ColumnDefinition(GridLength.Auto)
                ]
            };
            if (delete is not null)
            {
                buttons.Add(Ui.Dangerous("Видалити", async () =>
                {
                    if (await ConfirmAsync("Видалити?", deleteQuestion, "Так, видалити"))
                        await RunAsync(delete);
                }), 0);
            }

            buttons.Add(Ui.Quiet("Скасувати", () => layer.Close()), 2);
            buttons.Add(Ui.Primary("Зберегти", async () => await RunAsync(save)), 3);

            SaveOnEnter(fields, async () => await RunAsync(save));
            // The bar stays visible so that it is clear there is more below.
            var scroll = new ScrollView
            {
                Content = new ContentView { Content = fields, Padding = new Thickness(0, 0, 16, 0) },
                MaximumHeightRequest = 480,
                VerticalScrollBarVisibility = ScrollBarVisibility.Always
            };
            Show(layer, title, scroll, error, buttons);
            return done.Task;
        }

        /// <summary>Enter in a one-line field saves, also in fields added while the dialog is open.</summary>
        private static void SaveOnEnter(View fields, Action save)
        {
            void Hook(object? element)
            {
                if (element is Entry entry && entry.StyleId != OwnEnter)
                    entry.Completed += (_, _) => save();
            }

            foreach (var element in ((IVisualTreeElement)fields).GetVisualTreeDescendants())
                Hook(element);
            fields.DescendantAdded += (_, e) => Hook(e.Element);
        }

        public Task<bool> ConfirmAsync(string title, string question, string accept = "Так")
        {
            var done = new TaskCompletionSource<bool>();
            var layer = new DialogLayer();
            void Answer(bool value)
            {
                Remove(layer);
                done.TrySetResult(value);
            }

            layer.Close = () => Answer(false);
            var buttons = Ui.Row(Ui.Space, Ui.Quiet("Ні, залишити", () => Answer(false)), Ui.Primary(accept, () => Answer(true)));
            buttons.HorizontalOptions = LayoutOptions.End;
            Show(layer, title, Ui.Text(question), buttons);
            return done.Task;
        }

        private void Show(DialogLayer layer, string title, params View[] parts)
        {
            var body = new VerticalStackLayout { Spacing = 16 };
            body.Add(Ui.Text(title, 18, bold: true));
            foreach (var part in parts)
                body.Add(part);

            var card = Ui.Panel(body, 24);
            card.WidthRequest = 520;
            card.HorizontalOptions = LayoutOptions.Center;
            card.VerticalOptions = LayoutOptions.Center;
            card.Margin = 16;
            card.Stroke = new SolidColorBrush(Colors.Gray.WithAlpha(0.35f));
            card.StrokeThickness = 1;
            card.StrokeShape = new RoundRectangle { CornerRadius = 16 };

            // The shade swallows clicks so that nothing behind the dialog reacts.
            var shade = new BoxView { Color = Colors.Black.WithAlpha(0.55f) };
            shade.OnTap(() => { });
            layer.Add(shade);
            layer.Add(card);

            _host!.Add(layer);
            _host.IsVisible = true;
        }

        private void Remove(DialogLayer layer)
        {
            _host!.Remove(layer);
            _host.IsVisible = _host.Children.Count > 0;
        }

        private sealed class DialogLayer : Grid
        {
            public Action Close { get; set; } = () => { };
        }
    }
}
