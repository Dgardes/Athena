namespace Athena_UI
{
    public partial class App : Application
    {
        private readonly IServiceProvider _services;

        public App(IServiceProvider services)
        {
            InitializeComponent();
            _services = services;
            // Colours must exist before the first view is built.
            services.GetRequiredService<ThemeService>().Apply();
        }

        protected override Window CreateWindow(IActivationState? activationState)
        {
            var page = _services.GetRequiredService<MainPage>();
            var window = new Window(new AppShell(page))
            {
                Title = "Athena",
                TitleBar = page.TitleBar,
                Width = 1280,
                Height = 800,
                MinimumWidth = 1024,
                MinimumHeight = 640
            };
#if WINDOWS
            window.HandlerChanged += (_, _) =>
            {
                WinUI.MouseNavigation.Attach(window, page);
                WinUI.DialogKeys.Attach(window, _services.GetRequiredService<Dialogs>());
            };
#endif
            return window;
        }
    }
}
