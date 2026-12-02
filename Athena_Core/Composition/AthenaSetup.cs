using Athena_Core.Core;
using Athena_Core.Modules;
using Athena_Core.Modules.Alarm;
using Athena_Core.Modules.Calendar;
using Athena_Core.Modules.People;
using Athena_Core.Providers;
using Athena_Core.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Athena_Core.Composition;

/// <summary>
/// The only place that knows concrete implementations. Replacing a model, storage
/// or module means changing a registration here, not the core.
/// </summary>
public static class AthenaSetup
{
    public static IServiceCollection AddAthenaLlm(this IServiceCollection services, AthenaConfig config)
    {
        var model = config.ActiveModel;
        var key = Environment.GetEnvironmentVariable(model.ApiKeyVariable);
        if (string.IsNullOrWhiteSpace(key))
            throw new InvalidOperationException($"Не задано змінну середовища {model.ApiKeyVariable}.");

        var options = new ProviderOptions(model.Model, key);
        services.AddSingleton(new HttpClient { Timeout = TimeSpan.FromSeconds(90) });
        return config.Provider switch
        {
            "gemini" => services.AddSingleton<ILLMProvider>(sp => new GeminiProvider(sp.GetRequiredService<HttpClient>(), options)),
            "claude" => services.AddSingleton<ILLMProvider>(sp => new ClaudeProvider(sp.GetRequiredService<HttpClient>(), options)),
            _ => throw new InvalidOperationException($"Невідомий провайдер: {config.Provider}")
        };
    }

    /// <summary>
    /// Core, storage and modules. The caller registers ILLMProvider and INotificationService.
    /// Without memory the People Graph is not loaded at all and NullMemoryService is used.
    /// </summary>
    public static IServiceCollection AddAthena(this IServiceCollection services, string databasePath, bool withMemory)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddAthenaCore();
        services.AddSingleton(_ => new SqliteStorageProvider(databasePath));
        services.AddSingleton(sp => new ChangeTrackingStorage(sp.GetRequiredService<SqliteStorageProvider>()));
        services.AddSingleton<IStorageProvider>(sp => sp.GetRequiredService<ChangeTrackingStorage>());
        services.AddSingleton<ICalendarProvider, LocalCalendarProvider>();
        services.AddSingleton<ICalendarEditor, CalendarEditor>();
        services.AddSingleton<TaskCleanup>();
        services.AddSingleton<ITaskBriefing, TaskBriefing>();
        services.AddSingleton<SeedData>();
        services.AddSingleton<DemoSeedData>();

        services.AddSingleton<ICategoryStore, CategoryStore>();
        services.AddSingleton<CalendarModule>();
        services.AddSingleton<IModule>(sp => sp.GetRequiredService<CalendarModule>());
        services.AddSingleton<IPromptSection>(sp => sp.GetRequiredService<CalendarModule>());
        services.AddSingleton<AlarmModule>();
        services.AddSingleton<IModule>(sp => sp.GetRequiredService<AlarmModule>());
        services.AddSingleton<IReminderMonitor>(sp => sp.GetRequiredService<AlarmModule>());

        // The directory stays available to clients in both configurations.
        services.AddSingleton<IUserContext, UserContextStore>();
        services.AddSingleton<IPersonCategoryStore, PersonCategoryStore>();
        services.AddSingleton<PeopleModule>();
        services.AddSingleton<IPeopleDirectory>(sp => sp.GetRequiredService<PeopleModule>());
        services.AddSingleton<IPeopleEditor>(sp => sp.GetRequiredService<PeopleModule>());

        if (withMemory)
        {
            services.AddSingleton<IModule>(sp => sp.GetRequiredService<PeopleModule>());
            services.AddSingleton<IPromptSection>(sp => sp.GetRequiredService<PeopleModule>());
            services.AddSingleton<IMemoryService>(sp => sp.GetRequiredService<PeopleModule>());
        }
        else
        {
            services.AddSingleton<IMemoryService, NullMemoryService>();
        }

        return services;
    }

    /// <summary>ATHENA_DB points both clients at another database, e.g. a throwaway one for testing.</summary>
    public static string DefaultDatabasePath =>
        Environment.GetEnvironmentVariable("ATHENA_DB") is { Length: > 0 } path ? path : MainDatabasePath;

    /// <summary>The user's own database, whatever ATHENA_DB says.</summary>
    public static string MainDatabasePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Athena", "athena.db");
}
