using PMS.Application.DTOs.Assistant;

namespace PMS.Application.Services.Interfaces;

public interface IAssistantToolRegistry
{
    IReadOnlyList<LlmToolDefinition> Definitions { get; }
    Task<AssistantToolResult> ExecuteAsync(string name, string? argumentsJson, CancellationToken cancellationToken = default);
}
