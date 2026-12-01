namespace PMS.Application.DTOs.Assistant;

public sealed class LlmToolCall
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string ArgumentsJson { get; init; }
}
