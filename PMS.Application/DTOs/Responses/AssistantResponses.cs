using System.Text.Json.Nodes;

namespace PMS.Application.DTOs.Responses;

public sealed class AssistantSessionResponse
{
    public int SessionId { get; init; }
    public IReadOnlyList<AssistantMessageResponse> Messages { get; init; } = [];
}

public sealed class AssistantMessageResponse
{
    public required string Role { get; init; }
    public required string Content { get; init; }
    public string? ResponseType { get; init; }
    public JsonNode? Data { get; init; }
}
