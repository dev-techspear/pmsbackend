using System.Text.Json.Nodes;

namespace PMS.Application.DTOs.Responses;

public sealed class AssistantChatResponse
{
    public int SessionId { get; init; }
    public required string ResponseType { get; init; }
    public required string Response { get; init; }
    public JsonNode? Data { get; init; }
}
