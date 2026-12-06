using System.Text.Json.Nodes;

namespace PMS.Application.DTOs.Requests;

public sealed class AssistantChatRequest
{
    public string? Message { get; set; }
    public string? Action { get; set; }
    public JsonNode? FormData { get; set; }
    public string? OperationId { get; set; }
}
