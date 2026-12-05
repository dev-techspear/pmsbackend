using PMS.Application.Common.Interfaces;
using PMS.Application.DTOs.Assistant;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;

namespace PMS.Application.Services.Assistant.Tools;

public abstract class AssistantListTool : IAssistantTool
{
    private readonly IAccessScope _scope;
    private readonly IUserService _users;
    private readonly AssistantFilter _allowed;

    protected AssistantListTool(
        IAccessScope scope,
        IUserService users,
        AssistantFilter allowed,
        string name,
        string description,
        string kind)
    {
        _scope = scope;
        _users = users;
        _allowed = allowed;
        Name = name;
        Kind = kind;
        Definition = new LlmToolDefinition
        {
            Name = name,
            Description = description,
            ParametersJsonSchema = AssistantToolSchemas.List(allowed),
        };
    }

    public string Name { get; }
    public LlmToolDefinition Definition { get; }
    protected string Kind { get; }
    protected int Cap => AppConstants.AssistantToolResultCap;

    public async Task<AssistantToolResult> ExecuteAsync(string? argumentsJson, CancellationToken cancellationToken = default)
    {
        var args = await AssistantToolArguments.ReadAsync(argumentsJson, _allowed, _scope, _users, cancellationToken);
        if (args.Error != null) return AssistantToolResult.Fail(args.Error);
        return await FetchAsync(args, cancellationToken);
    }

    protected abstract Task<AssistantToolResult> FetchAsync(AssistantToolArguments args, CancellationToken cancellationToken);
}
