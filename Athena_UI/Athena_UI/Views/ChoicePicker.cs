namespace Athena_UI.Views
{
    public sealed record Choice(string Id, string Title);

    /// <summary>
    /// A drop-down with "nothing chosen" first and "add a new one" last, so that a category
    /// can be created without leaving the dialog.
    /// </summary>
    public static class ChoicePicker
    {
        /// <param name="add">Returns the id of what was created, or null when the user cancelled.</param>
        /// <returns>The control and a way to read the chosen id (null for the first item).</returns>
        public static async Task<(Picker Picker, Func<string?> Selected)> CreateAsync(
            string name,
            string? selected,
            string none,
            string addTitle,
            Func<Task<IReadOnlyList<Choice>>> load,
            Func<Task<string?>> add)
        {
            var all = await load();
            var picker = new Picker();
            SemanticProperties.SetDescription(picker, name);
            var filling = false;
            var chosen = selected;

            void Fill()
            {
                filling = true;
                picker.ItemsSource = new[] { none }.Concat(all.Select(c => c.Title)).Append(addTitle).ToList();
                picker.SelectedIndex = all.ToList().FindIndex(c => c.Id == chosen) + 1;
                filling = false;
            }

            picker.SelectedIndexChanged += (_, _) =>
            {
                var index = picker.SelectedIndex;
                if (filling || index < 0)
                    return;

                if (index <= all.Count)
                {
                    chosen = index == 0 ? null : all[index - 1].Id;
                    return;
                }

                // After the drop-down has closed: the list cannot be replaced while it is choosing.
                picker.Dispatcher.Dispatch(async () =>
                {
                    if (await add() is { } created)
                    {
                        all = await load();
                        chosen = created;
                    }

                    Fill();
                });
            };
            Fill();
            return (picker, () => chosen);
        }
    }
}
