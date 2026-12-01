namespace PMS.Application.DTOs.Assistant;

public sealed class LlmResult
{
    public string? Content { get; init; }
    public IReadOnlyList<LlmToolCall> ToolCalls { get; init; } = [];
}
