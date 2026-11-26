using Athena_Core.Core;
using Athena_Core.Modules;

namespace Athena_UI
{
    /// <summary>In-app notifications: pages subscribe and show the message.</summary>
    public sealed class UiNotificationService : INotificationService
    {
        public event Action<string>? Received;

        public Task NotifyAsync(string message, CancellationToken ct = default)
        {
            MainThread.BeginInvokeOnMainThread(() => Received?.Invoke(message));
            return Task.CompletedTask;
        }
    }

    /// <summary>Keeps the app usable (people, calendar) when the model cannot be configured.</summary>
    public sealed class UnavailableProvider(string reason) : ILLMProvider
    {
        public string ProviderId => "unavailable";

        public string ModelName => "модель недоступна";

        public Task<LLMResponse> SendAsync(
            string systemPrompt, IReadOnlyList<ChatMessage> history, IReadOnlyList<ToolDefinition> tools,
            LLMSettings settings, CancellationToken ct = default) =>
            throw new LLMException(reason);
    }

    /// <summary>Seeds the database once, before the first page reads it.</summary>
    public sealed class AppData(SeedData seed)
    {
        private Task? _ready;

        public Task EnsureReadyAsync() => _ready ??= Task.Run(() => seed.EnsureSeededAsync());
    }
}
