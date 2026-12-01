namespace PMS.Application.DTOs.Assistant;

public sealed class LlmToolDefinition
{
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required string ParametersJsonSchema { get; init; }
}
