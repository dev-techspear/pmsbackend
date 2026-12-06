using System.Text.Json.Nodes;
using PMS.Application.Common.Interfaces;
using PMS.Application.DTOs.Assistant;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;

namespace PMS.Application.Services.Assistant.Tools;

public sealed class MyPermissionsTool : IAssistantTool
{
    private readonly IAccessScope _scope;
    private readonly IUserService _users;

    public MyPermissionsTool(IAccessScope scope, IUserService users)
    {
        _scope = scope;
        _users = users;
    }

    public string Name => AppConstants.AssistantToolMyPermissions;

    public LlmToolDefinition Definition { get; } = new()
    {
        Name = AppConstants.AssistantToolMyPermissions,
        Description = AppConstants.AssistantToolMyPermissionsDescription,
        ParametersJsonSchema = AssistantToolSchemas.Empty(),
    };

    public async Task<AssistantToolResult> ExecuteAsync(string? argumentsJson, CancellationToken cancellationToken = default)
    {
        var args = AssistantToolArguments.ParseClosed(argumentsJson);
        if (args.Error != null) return AssistantToolResult.Fail(args.Error);
        cancellationToken.ThrowIfCancellationRequested();

        if (_scope.UserId is not int userId)
            return AssistantToolResult.Fail(AppConstants.AssistantToolNoUserMessage);

        var user = await _users.GetUserByIdAsync(userId);
        if (user == null)
            return AssistantToolResult.Fail(AppConstants.AssistantToolNoUserMessage);

        var items = new List<AssistantToolItem>
        {
            new()
            {
                Email = user.Email,
                Role = user.Role?.Name,
                IsAdmin = _scope.IsAdmin,
            },
        };

        if (user.Role?.Permissions is JsonObject permissions)
        {
            foreach (var prop in permissions)
            {
                if (prop.Value is not JsonValue value) continue;
                string? level = null;
                if (value.TryGetValue<bool>(out var flag))
                    level = flag ? AppConstants.ViewLevelAll : null;
                else if (value.TryGetValue<string>(out var text))
                    level = text;
                if (level is AppConstants.ViewLevelAll or AppConstants.ViewLevelOwned or AppConstants.ViewLevelAssociated)
                    items.Add(new AssistantToolItem { Key = prop.Key, Level = level });
            }
        }

        return AssistantToolResult.Ok(null, items, false);
    }
}
