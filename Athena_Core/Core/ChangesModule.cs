using System.Text.Json.Nodes;

namespace Athena_Core.Core;

/// <summary>
/// Lets the model undo what the assistant changed in this conversation, through the change log,
/// instead of reversing it by hand with other tools.
/// </summary>
public sealed class ChangesModule(ChangeLog changes, SessionManager session) : IModule
{
    public const string ModuleId = "athena.changes";
    public const string UndoTool = "undo_changes";

    public string Id => ModuleId;

    public string Name => "Changes";

    public IReadOnlyList<ToolDefinition> GetTools() =>
    [
        new ToolDefinition(UndoTool,
            "Скасувати зміни, які асистент зробив у цій розмові (події, нагадування, люди), і повернути дані до " +
            "попереднього стану. Викликай, коли користувач просить скасувати, відмінити чи повернути як було; " +
            "не відновлюй дані вручну перенесенням, видаленням чи створенням.",
            new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["scope"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["enum"] = new JsonArray("last", "conversation"),
                        ["description"] = "last — лише останні зміни (одна відповідь асистента); " +
                            "conversation — усі зміни цієї розмови, від найновіших до найстаріших"
                    }
                },
                ["required"] = new JsonArray("scope")
            })
        {
            Label = "скасування змін"
        }
    ];

    public async Task<ModuleResult> ExecuteAsync(
        string toolName, JsonObject parameters, IModuleContext ctx, CancellationToken ct = default)
    {
        if (toolName != UndoTool)
            return ModuleResult.Fail($"Невідомий інструмент: {toolName}");

        var scope = parameters["scope"]?.ToString().Trim().ToLowerInvariant();
        if (scope is not ("last" or "conversation"))
            return ModuleResult.Fail("Параметр scope має бути last або conversation.");

        var logged = (await changes.GetAllAsync(ct)).Where(c => !c.Undone).Select(c => c.Id).ToHashSet();
        // Newest first: an older change can only be restored once the newer ones over it are gone.
        var open = session.ChangeIds.Where(logged.Contains).Reverse().ToList();
        if (open.Count == 0)
            return ModuleResult.Fail("У цій розмові немає змін, які можна скасувати.");

        var undone = new List<string>();
        foreach (var id in scope == "last" ? open.Take(1) : open)
        {
            var result = await changes.UndoAsync(id, ct);
            if (!result.Success)
            {
                var before = undone.Count == 0 ? "" : $"Уже скасовано:\n{string.Join('\n', undone)}\n";
                return ModuleResult.Fail($"{before}Далі скасувати не вдалося: {result.Message}");
            }

            session.ForgetChange(id);
            session.Notes.Add($"Користувач скасував зміни, вони більше не діють. {result.Message}");
            undone.Add(result.Message);
        }

        return ModuleResult.Ok(string.Join('\n', undone));
    }
}
