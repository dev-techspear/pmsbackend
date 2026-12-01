namespace PMS.Application.DTOs.Assistant;

public sealed class LlmMessage
{
    public required string Role { get; init; }
    public string? Content { get; init; }
    public string? Name { get; init; }
    public string? ToolCallId { get; init; }
    public IReadOnlyList<LlmToolCall> ToolCalls { get; init; } = [];
}
