using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using PMS.Application.Common.Interfaces;
using PMS.Domain.Constants;

namespace PMS.Mcp;

/// <summary>
/// Loads the caller's AccessScope for MCP tool calls (controller filters do not run on /mcp).
/// </summary>
public sealed class McpRequestContext
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly IHttpContextAccessor _http;
    private readonly IAccessScope _scope;

    public McpRequestContext(IHttpContextAccessor http, IAccessScope scope)
    {
        _http = http;
        _scope = scope;
    }

    public int UserId => _scope.UserId
        ?? throw new InvalidOperationException(AppConstants.McpNoUserMessage);

    public int TokenId
    {
        get
        {
            var raw = _http.HttpContext?.User.FindFirst("mcp_token_id")?.Value
                ?? throw new InvalidOperationException(AppConstants.McpNoTokenMessage);
            if (!int.TryParse(raw, out var tokenId))
                throw new InvalidOperationException(AppConstants.McpNoTokenMessage);
            return tokenId;
        }
    }

    public async Task EnsureScopeAsync(CancellationToken cancellationToken)
    {
        if (_scope.IsLoaded) return;
        var user = _http.HttpContext?.User
            ?? throw new InvalidOperationException(AppConstants.McpNoUserMessage);
        var id = user.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? throw new InvalidOperationException(AppConstants.McpNoUserMessage);
        if (!int.TryParse(id, out var userId))
            throw new InvalidOperationException(AppConstants.McpNoUserMessage);
        await _scope.LoadAsync(userId);
    }

    public int ResolvePageSize(int? pageSize)
    {
        var size = pageSize ?? AppConstants.McpDefaultPageSize;
        if (size < 1 || size > AppConstants.McpMaxPageSize)
            throw new InvalidOperationException(AppConstants.McpPageSizeRefusedMessage);
        return size;
    }

    public void EnsurePermission(string permissionId)
    {
        if (_scope.IsAdmin) return;
        if (_scope.Level(permissionId) == null)
            throw new InvalidOperationException(AppConstants.McpPermissionDeniedMessage);
    }

    /// <summary>
    /// What a failed write tells the caller. Our own refusals (permission, limits, not found) are
    /// InvalidOperationException with a written message and pass through; anything else is logged and replaced by a
    /// generic line, so database or framework text never reaches an MCP client.
    /// </summary>
    public static string SafeError(Exception ex, Microsoft.Extensions.Logging.ILogger logger)
    {
        if (ex is InvalidOperationException) return ex.Message;
        logger.LogError(ex, "MCP write failed.");
        return AppConstants.McpWriteFailedMessage;
    }

    public static string Json(object? value) =>
        McpDataSafety.WrapJson(JsonSerializer.Serialize(value, JsonOptions));
}
