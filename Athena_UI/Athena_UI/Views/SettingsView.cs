namespace Athena_UI.Views
{
    public sealed class SettingsView(ThemeService theme) : ContentView, IScreen
    {
        public Task RefreshAsync()
        {
            var themes = Ui.Row(Ui.Space,
                Ui.Secondary("Темна тема", async () => await theme.SetAsync(true)),
                Ui.Secondary("Світла тема", async () => await theme.SetAsync(false)));
            var card = Ui.Panel(Ui.Column(16, Ui.Heading("Тема"), themes), 24);
            card.WidthRequest = 720;
            card.HorizontalOptions = LayoutOptions.Center;
            card.VerticalOptions = LayoutOptions.Start;
            Content = new ScrollView { Content = card };
            return Task.CompletedTask;
        }
    }
}
