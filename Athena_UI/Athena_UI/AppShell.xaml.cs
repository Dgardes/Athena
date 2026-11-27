namespace Athena_UI
{
    public partial class AppShell : Shell
    {
        /// <summary>Navigation between tabs is drawn by the page itself.</summary>
        public AppShell(MainPage page)
        {
            InitializeComponent();
            Items.Add(new ShellContent { Route = "main", Content = page });
        }
    }
}
