using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Athena_Core.Core;

public static class CoreServiceCollectionExtensions
{
    /// <summary>
    /// Registers Agent Core. The caller must also register ILLMProvider, ChangeTrackingStorage
    /// (as the IStorageProvider), IMemoryService, INotificationService and the modules.
    /// </summary>
    public static IServiceCollection AddAthenaCore(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(new LLMSettings());
        services.AddSingleton<Router>();
        // Modules call each other through the context, which needs the router that holds the modules.
        services.AddSingleton(sp => new Lazy<Router>(sp.GetRequiredService<Router>));
        services.AddSingleton<IModuleContext, ModuleContext>();
        services.AddSingleton<SessionManager>();
        services.AddSingleton<IAutonomySettings, StoredAutonomySettings>();
        services.AddSingleton<SettingsCommands>();
        services.AddSingleton<MemorySwitch>();
        services.AddSingleton<ITaskSettings, StoredTaskSettings>();
        services.AddSingleton<ICharacterSettings, StoredCharacterSettings>();
        services.AddSingleton<ChangeLog>();
        services.AddSingleton<IModule, ChangesModule>();
        services.AddSingleton<MemoryInjector>();
        services.AddSingleton<AthenaAgent>();
        services.AddSingleton<ChatSessionStore>();
        services.AddSingleton<ChatService>();
        return services;
    }
}
