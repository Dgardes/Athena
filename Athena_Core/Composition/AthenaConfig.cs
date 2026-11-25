using System.Text.Json;

namespace Athena_Core.Composition;

public sealed record ModelConfig(string Model, string ApiKeyVariable);

/// <summary>Settings from athena.config.json. API keys come only from environment variables.</summary>
public sealed record AthenaConfig(string Provider, Dictionary<string, ModelConfig> Providers)
{
    public const string FileName = "athena.config.json";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    public static AthenaConfig Load(string? path = null)
    {
        path ??= Path.Combine(AppContext.BaseDirectory, FileName);
        var config = JsonSerializer.Deserialize<AthenaConfig>(File.ReadAllText(path), Json)
            ?? throw new InvalidOperationException($"Порожній файл конфігурації: {path}");

        var provider = Environment.GetEnvironmentVariable("ATHENA_PROVIDER");
        return string.IsNullOrWhiteSpace(provider) ? config : config with { Provider = provider };
    }

    public ModelConfig ActiveModel
    {
        get
        {
            var model = Providers.GetValueOrDefault(Provider)
                ?? throw new InvalidOperationException($"У конфігурації немає провайдера «{Provider}».");
            var overridden = Environment.GetEnvironmentVariable("ATHENA_MODEL");
            return string.IsNullOrWhiteSpace(overridden) ? model : model with { Model = overridden };
        }
    }
}
