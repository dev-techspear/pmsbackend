using PMS.Application.Common.Interfaces;
using PMS.Domain.Constants;

namespace PMS.Mcp;

/// <summary>
/// The one place that answers "may this user call this tool" from <see cref="AppConstants.McpToolPermissions"/>.
/// The call-tool filter and the "which tools can I use" endpoint both use it, so they cannot disagree.
/// </summary>
public static class McpToolAccess
{
    public enum Decision { Allowed, Denied, UnknownTool }

    public static Decision Decide(IAccessScope scope, string toolName)
    {
        if (!AppConstants.McpToolPermissions.TryGetValue(toolName, out var required)) return Decision.UnknownTool;
        if (required == null || scope.IsAdmin || scope.Level(required) != null) return Decision.Allowed;
        return Decision.Denied;
    }

    /// <summary>Tool names the user may call (the test-only write probe is never listed). Needs mcp-use as well.</summary>
    public static IReadOnlyList<string> AllowedTools(IAccessScope scope)
    {
        if (!scope.IsAdmin && scope.Level(AppConstants.PermMcpUse) == null) return [];
        return AppConstants.McpToolPermissions.Keys
            .Where(k => k != AppConstants.McpToolWriteProbe && Decide(scope, k) == Decision.Allowed)
            .OrderBy(k => k, StringComparer.Ordinal)
            .ToList();
    }
}
