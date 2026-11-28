using Athena_Core.Composition;
using Athena_Core.Core;
using Microsoft.Extensions.Logging;

namespace Athena_UI
{
    public static class MauiProgram
    {
        public static MauiApp CreateMauiApp()
        {
            var builder = MauiApp.CreateBuilder();
            builder
                .UseMauiApp<App>()
                .ConfigureFonts(fonts =>
                {
                    fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                    fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
                });

#if DEBUG
            builder.Logging.AddDebug();
#endif

            ConfigureAthena(builder.Services);
            return builder.Build();
        }

        private static void ConfigureAthena(IServiceCollection services)
        {
            services.AddSingleton<UiNotificationService>();
            services.AddSingleton<INotificationService>(sp => sp.GetRequiredService<UiNotificationService>());

            var model = new Views.ModelInfo("не налаштовано", "не налаштовано", "GEMINI_API_KEY", false);
            try
            {
                var config = AthenaConfig.Load();
                var active = config.ActiveModel;
                // Only whether the variable is set; its value stays inside the provider.
                model = new Views.ModelInfo(config.Provider, active.Model, active.ApiKeyVariable,
                    !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(active.ApiKeyVariable)));
                services.AddAthenaLlm(config);
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or System.Text.Json.JsonException)
            {
                services.AddSingleton<ILLMProvider>(new UnavailableProvider(ex.Message));
            }

            services.AddSingleton(model);

            // The same database as the console client.
            services.AddAthena(AthenaSetup.DefaultDatabasePath, withMemory: true);
            services.AddSingleton<AppData>();

            services.AddSingleton<ThemeService>();
            services.AddSingleton<Navigator>();
            services.AddSingleton<Dialogs>();
            services.AddSingleton<Views.EventEditor>();
            services.AddSingleton<Views.EventCategoryEditor>();
            services.AddSingleton<Views.TaskSettingsSection>();
            services.AddSingleton<Views.PersonEditor>();
            services.AddSingleton<Views.PersonCategoryEditor>();
            // Each screen that shows a day has its own panel: a view has one parent.
            services.AddTransient<Views.DayPanel>();
            services.AddSingleton<Views.QuickSettings>();

            services.AddSingleton<Views.ChatView>();
            services.AddSingleton<CalendarPage>();
            services.AddSingleton<PeoplePage>();
            services.AddSingleton<Views.SettingsView>();
            services.AddSingleton<MainPage>();
        }
    }
}
