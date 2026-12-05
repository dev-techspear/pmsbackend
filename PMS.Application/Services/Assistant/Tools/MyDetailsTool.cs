using PMS.Application.Common.Interfaces;
using PMS.Application.DTOs.Assistant;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;

namespace PMS.Application.Services.Assistant.Tools;

public sealed class MyDetailsTool : IAssistantTool
{
    private readonly IAccessScope _scope;
    private readonly IUserService _users;

    public MyDetailsTool(IAccessScope scope, IUserService users)
    {
        _scope = scope;
        _users = users;
    }

    public string Name => AppConstants.AssistantToolMyDetails;

    public LlmToolDefinition Definition { get; } = new()
    {
        Name = AppConstants.AssistantToolMyDetails,
        Description = AppConstants.AssistantToolMyDetailsDescription,
        ParametersJsonSchema = AssistantToolSchemas.Empty(),
    };

    public async Task<AssistantToolResult> ExecuteAsync(string? argumentsJson, CancellationToken cancellationToken = default)
    {
        var args = AssistantToolArguments.ParseClosed(argumentsJson);
        if (args.Error != null) return AssistantToolResult.Fail(args.Error);
        cancellationToken.ThrowIfCancellationRequested();

        var userId = _scope.UserId;
        if (userId == null)
            return AssistantToolResult.Fail(AppConstants.AssistantToolNoUserMessage);

        var user = await _users.GetUserByIdAsync(userId.Value);
        if (user == null)
            return AssistantToolResult.Fail(AppConstants.AssistantToolNoUserMessage);

        return AssistantToolResult.Ok(null,
        [
            new AssistantToolItem
            {
                Id = user.Id,
                PublicId = user.PublicId,
                Name = user.DisplayName ?? user.FirstName,
                Email = user.Email,
                Role = user.Role?.Name,
            },
        ], false);
    }
}
