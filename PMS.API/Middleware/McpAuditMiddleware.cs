using System.Diagnostics;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using PMS.API.Security;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;

namespace PMS.API.Middleware;

/// <summary>
/// Records one McpAuditLog row per tools/call on /mcp (token, tool, redacted args, outcome, duration).
/// </summary>
public sealed class McpAuditMiddleware
{
    private readonly RequestDelegate _next;

    public McpAuditMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context, IMcpAuditService audit)
    {
        if (!IsMcpToolsCall(context))
        {
            await _next(context);
            return;
        }

        context.Request.EnableBuffering();
        string body;
        using (var reader = new StreamReader(context.Request.Body, Encoding.UTF8, detectEncodingFromByteOrderMarks: false, leaveOpen: true))
        {
            body = await reader.ReadToEndAsync();
            context.Request.Body.Position = 0;
        }

        var (tool, argsJson) = ParseToolsCall(body);
        var sw = Stopwatch.StartNew();
        Exception? error = null;
        try
        {
            await _next(context);
        }
        catch (Exception ex)
        {
            error = ex;
            throw;
        }
        finally
        {
            sw.Stop();
            var tokenClaim = context.User.FindFirst(McpPatAuthenticationHandler.TokenIdClaim)?.Value;
            var userClaim = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (int.TryParse(tokenClaim, out var tokenId) && int.TryParse(userClaim, out var userId) && tool != null)
            {
                var refused = context.Items.ContainsKey(AppConstants.McpRefusedItemKey);
                var outcome = refused
                    ? AppConstants.McpAuditOutcomeDenied
                    : error != null || context.Response.StatusCode >= 400
                        ? AppConstants.McpAuditOutcomeError
                        : AppConstants.McpAuditOutcomeOk;
                var redacted = audit.RedactArguments(argsJson);
                try
                {
                    await audit.RecordAsync(tokenId, userId, tool, redacted, outcome, (int)sw.ElapsedMilliseconds, context.RequestAborted);
                }
                catch
                {
                    // Audit must not break the MCP response path.
                }
            }
        }
    }

    private static bool IsMcpToolsCall(HttpContext context) =>
        HttpMethods.IsPost(context.Request.Method)
        && context.Request.Path.StartsWithSegments(AppConstants.McpPath, StringComparison.OrdinalIgnoreCase);

    private static (string? Tool, string? ArgsJson) ParseToolsCall(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
            if (!doc.RootElement.TryGetProperty("method", out var method)
                || !string.Equals(method.GetString(), "tools/call", StringComparison.Ordinal))
                return (null, null);
            if (!doc.RootElement.TryGetProperty("params", out var p))
                return (AppConstants.McpAuditOutcomeOther, "{}");
            var tool = p.TryGetProperty("name", out var n) ? n.GetString() : null;
            var args = p.TryGetProperty("arguments", out var a) ? a.GetRawText() : "{}";
            return (tool, args);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }
}
