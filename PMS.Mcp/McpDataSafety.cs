using System.Text.Json;
using System.Text.Json.Nodes;
using PMS.Domain.Constants;

namespace PMS.Mcp;

/// <summary>
/// Wraps free-text bodies as quoted data so prompt-injection content is inert in MCP results.
/// </summary>
public static class McpDataSafety
{
    private static readonly HashSet<string> TextFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "description", "task_name", "bug_name", "milestone_name", "name", "body", "comment", "tags", "note",
    };

    public static string Quote(string? value)
    {
        if (string.IsNullOrEmpty(value)) return value ?? string.Empty;
        return AppConstants.McpQuotedDataPrefix + value;
    }

    public static string WrapJson(string json)
    {
        try
        {
            var node = JsonNode.Parse(json);
            if (node is null) return json;
            WrapNode(node);
            return node.ToJsonString();
        }
        catch (JsonException)
        {
            return json;
        }
    }

    private static void WrapNode(JsonNode node)
    {
        if (node is JsonObject obj)
        {
            foreach (var prop in obj.ToList())
            {
                if (prop.Value is JsonValue val && val.TryGetValue<string>(out var s) && TextFields.Contains(prop.Key))
                {
                    if (!s.StartsWith(AppConstants.McpQuotedDataPrefix, StringComparison.Ordinal))
                        obj[prop.Key] = Quote(s);
                }
                else if (prop.Value != null)
                {
                    WrapNode(prop.Value);
                }
            }
        }
        else if (node is JsonArray arr)
        {
            foreach (var child in arr)
            {
                if (child != null) WrapNode(child);
            }
        }
    }
}
