using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Athena_Core.Core;

namespace Athena_Core.Modules;

public static class ModuleIds
{
    public const string People = "athena.people";
    public const string Calendar = "athena.calendar";
    public const string Alarm = "athena.alarm";
}

/// <summary>Helpers for tool schemas, arguments and results shared by the modules.</summary>
internal static class ToolSupport
{
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static ToolDefinition Tool(string name, string description, params (string Name, JsonObject Schema, bool Required)[] parameters)
    {
        var properties = new JsonObject();
        var required = new JsonArray();
        foreach (var parameter in parameters)
        {
            properties[parameter.Name] = parameter.Schema;
            if (parameter.Required)
                required.Add(parameter.Name);
        }

        var schema = new JsonObject { ["type"] = "object", ["properties"] = properties };
        if (required.Count > 0)
            schema["required"] = required;
        return new ToolDefinition(name, description, schema);
    }

    public static JsonObject Text(string description) => new() { ["type"] = "string", ["description"] = description };

    public static JsonObject Integer(string description) => new() { ["type"] = "integer", ["description"] = description };

    public static JsonObject Flag(string description) => new() { ["type"] = "boolean", ["description"] = description };

    public static bool? OptionalBool(this JsonObject args, string name) =>
        bool.TryParse(args[name]?.ToString(), out var value) ? value : null;

    public static JsonObject TextList(string description) => new()
    {
        ["type"] = "array",
        ["description"] = description,
        ["items"] = new JsonObject { ["type"] = "string" }
    };

    public static string? OptionalString(this JsonObject args, string name)
    {
        var value = args[name]?.ToString().Trim();
        return string.IsNullOrEmpty(value) ? null : value;
    }

    public static string RequiredString(this JsonObject args, string name) =>
        args.OptionalString(name) ?? throw new ArgumentException($"Не задано параметр {name}.");

    public static int? OptionalInt(this JsonObject args, string name) =>
        double.TryParse(args[name]?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            ? (int)number
            : null;

    public static IReadOnlyList<string> StringList(this JsonObject args, string name) => args[name] switch
    {
        JsonArray array => array.Select(x => x?.ToString().Trim() ?? "").Where(x => x.Length > 0).ToList(),
        { } single when single.ToString().Trim().Length > 0 => [single.ToString().Trim()],
        _ => []
    };

    /// <summary>Local wall-clock time; an offset sent by the model is ignored.</summary>
    public static DateTime RequiredDateTime(this JsonObject args, string name)
    {
        var text = args.RequiredString(name);
        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var value)
            ? value.DateTime
            : throw new ArgumentException($"Некоректна дата в параметрі {name}: {text}. Формат: yyyy-MM-ddTHH:mm.");
    }

    public static ModuleResult Result(object value) => ModuleResult.Ok(JsonSerializer.Serialize(value, Json));

    public static string Format(DateTime value) => value.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture);

    public static string NewId() => Guid.NewGuid().ToString("N")[..8];
}
