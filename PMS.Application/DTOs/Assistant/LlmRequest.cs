namespace PMS.Application.DTOs.Assistant;

public sealed class LlmRequest
{
    public required IReadOnlyList<LlmMessage> Messages { get; init; }
    public IReadOnlyList<LlmToolDefinition> Tools { get; init; } = [];
}
