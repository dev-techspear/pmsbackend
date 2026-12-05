using System.Text.Json.Nodes;
using PMS.Domain.Constants;

namespace PMS.Application.Services.Assistant.Tools;

public static class AssistantToolSchemas
{
    public static string Empty() => """{"type":"object","additionalProperties":false,"properties":{}}""";

    public static string List(AssistantFilter allowed)
    {
        var properties = new JsonObject
        {
            [AppConstants.AssistantToolArgScope] = new JsonObject
            {
                ["type"] = "string",
                ["enum"] = new JsonArray(AppConstants.AssistantToolScopeMine, AppConstants.AssistantToolScopeAll),
            },
        };
        Add(properties, allowed, AssistantFilter.Name, AppConstants.AssistantToolArgName);
        Add(properties, allowed, AssistantFilter.PublicId, AppConstants.AssistantToolArgPublicId);
        Add(properties, allowed, AssistantFilter.Status, AppConstants.AssistantToolArgStatusId);
        Add(properties, allowed, AssistantFilter.Priority, AppConstants.AssistantToolArgPriorityId);
        Add(properties, allowed, AssistantFilter.Person, AppConstants.AssistantToolArgPerson);

        return new JsonObject
        {
            ["type"] = "object",
            ["additionalProperties"] = false,
            ["properties"] = properties,
        }.ToJsonString();
    }

    private static void Add(JsonObject properties, AssistantFilter allowed, AssistantFilter flag, string name)
    {
        if (!allowed.HasFlag(flag)) return;
        var type = flag is AssistantFilter.Status or AssistantFilter.Priority ? "integer" : "string";
        properties[name] = new JsonObject { ["type"] = type };
    }
}
