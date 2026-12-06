using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using PMS.Application.Common.Interfaces;
using PMS.Domain.Constants;

namespace PMS.Mcp;

/// <summary>
/// Runs before every MCP tool call (controller filters do not run on /mcp). Two rules, one place, so a new tool
/// cannot skip them: the caller must hold mcp-use, and a personal access token without the write scope may only
/// call tools marked read-only. A tool with no read-only annotation counts as a write.
/// </summary>
public static class McpAccessFilter
{
    public static McpRequestHandler<CallToolRequestParams, CallToolResult> Create(
        McpRequestHandler<CallToolRequestParams, CallToolResult> next) =>
        async (context, cancellationToken) =>
        {
            var refusal = await CheckAsync(context, cancellationToken);
            if (refusal == null) return await next(context, cancellationToken);
            // The HTTP response is still 200, so tell the audit middleware this call was refused.
            context.Services?.GetService<IHttpContextAccessor>()?.HttpContext?.Items[AppConstants.McpRefusedItemKey] = true;
            return refusal;
        };

    private static async ValueTask<CallToolResult?> CheckAsync(
        RequestContext<CallToolRequestParams> context, CancellationToken cancellationToken)
    {
        var services = context.Services ?? throw new InvalidOperationException(AppConstants.McpNoUserMessage);
        var user = services.GetRequiredService<IHttpContextAccessor>().HttpContext?.User;
        if (user is null) return Refuse(AppConstants.McpNoUserMessage);

        await services.GetRequiredService<McpRequestContext>().EnsureScopeAsync(cancellationToken);
        var scope = services.GetRequiredService<IAccessScope>();
        if (!scope.IsAdmin && scope.Level(AppConstants.PermMcpUse) == null)
            return Refuse(AppConstants.McpUseRequiredMessage);

        var isToken = user.FindFirst(AppConstants.McpTokenIdClaim) != null;
        if (isToken)
        {
            var readOnly = (context.MatchedPrimitive as McpServerTool)?.ProtocolTool.Annotations?.ReadOnlyHint == true;
            var canWrite = user.FindAll(AppConstants.McpScopeClaim).Any(c => c.Value == AppConstants.McpScopeWrite);
            if (!readOnly && !canWrite) return Refuse(AppConstants.McpTokenReadOnlyMessage);
        }

        // Deny by default: a tool not in the table is refused, whoever is calling.
        var toolName = context.Params?.Name ?? string.Empty;
        if (!AppConstants.McpToolPermissions.TryGetValue(toolName, out var required))
            return Refuse(AppConstants.McpToolNotPermittedMessage);
        if (required != null && !scope.IsAdmin && scope.Level(required) == null)
            return Refuse(AppConstants.McpPermissionDeniedMessage);

        return null;
    }

    private static CallToolResult Refuse(string message) => new()
    {
        IsError = true,
        Content = [new TextContentBlock { Text = message }],
    };
}
