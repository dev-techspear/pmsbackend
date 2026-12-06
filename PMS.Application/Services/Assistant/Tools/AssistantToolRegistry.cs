using PMS.Application.DTOs.Assistant;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;

namespace PMS.Application.Services.Assistant.Tools;

public sealed class AssistantToolRegistry : IAssistantToolRegistry
{
    private static readonly string[] Names =
    [
        AppConstants.AssistantToolMyDetails,
        AppConstants.AssistantToolMyPermissions,
        AppConstants.AssistantToolProjects,
        AppConstants.AssistantToolTasks,
        AppConstants.AssistantToolTaskLists,
        AppConstants.AssistantToolIssues,
        AppConstants.AssistantToolMilestones,
        AppConstants.AssistantToolTimeLogs,
        AppConstants.AssistantToolRequestForm,
    ];

    private readonly IReadOnlyDictionary<string, IAssistantTool> _tools;

    public AssistantToolRegistry(IEnumerable<IAssistantTool> tools)
    {
        _tools = tools.ToDictionary(tool => tool.Name, StringComparer.Ordinal);
        if (!_tools.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(Names))
            throw new InvalidOperationException(AppConstants.AssistantToolRegistryMismatchMessage);
    }

    public IReadOnlyList<LlmToolDefinition> Definitions =>
        Names.Select(name => _tools[name].Definition).ToList();

    public Task<AssistantToolResult> ExecuteAsync(string name, string? argumentsJson, CancellationToken cancellationToken = default)
    {
        if (!_tools.TryGetValue(name, out var tool))
            return Task.FromResult(AssistantToolResult.Fail(AppConstants.AssistantToolUnknownToolMessage));
        return tool.ExecuteAsync(argumentsJson, cancellationToken);
    }
}
