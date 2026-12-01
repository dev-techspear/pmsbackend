using PMS.Application.DTOs.Assistant;

namespace PMS.Application.Services.Interfaces;

public interface IAssistantTool
{
    string Name { get; }
    LlmToolDefinition Definition { get; }
    Task<AssistantToolResult> ExecuteAsync(string? argumentsJson, CancellationToken cancellationToken = default);
}
