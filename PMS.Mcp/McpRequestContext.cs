using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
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

    public static string Json(object? value) => JsonSerializer.Serialize(value, JsonOptions);
}
