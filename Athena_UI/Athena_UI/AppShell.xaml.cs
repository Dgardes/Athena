namespace Athena_UI
{
    public partial class AppShell : Shell
    {
        public AppShell(IServiceProvider services)
        {
            InitializeComponent();

            var tabs = new TabBar();
            tabs.Items.Add(Tab<MainPage>("Чат", "chat"));
            tabs.Items.Add(Tab<PeoplePage>("Люди", "people"));
            tabs.Items.Add(Tab<CalendarPage>("Календар", "calendar"));
            Items.Add(tabs);

            ShellContent Tab<TPage>(string title, string route) where TPage : Page => new()
            {
                Title = title,
                Route = route,
                ContentTemplate = new DataTemplate(() => services.GetRequiredService<TPage>())
            };
        }
    }
}
