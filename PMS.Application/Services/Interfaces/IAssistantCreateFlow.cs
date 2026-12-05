using System.Text.Json.Nodes;
using PMS.Application.Common;
using PMS.Application.DTOs.Assistant;

namespace PMS.Application.Services.Interfaces;

public interface IAssistantCreateFlow
{
    string FormType { get; }
    string CreatePermission { get; }
    Task<AssistantFormPayload> BuildFormAsync(CancellationToken cancellationToken = default);
    Task<AssistantValidatedForm> ValidateAsync(JsonNode? formData, CancellationToken cancellationToken = default);
    Task<JsonNode> ExecuteAsync(string payloadJson, string actorId, CancellationToken cancellationToken = default);
}

public sealed class AssistantFormPayload
{
    public required string FormType { get; init; }
    public required JsonObject Prefill { get; init; }
    public required JsonObject Options { get; init; }
}

public sealed class AssistantValidatedForm
{
    public required string PayloadJson { get; init; }
    public required IReadOnlyList<AssistantSummaryItem> Summary { get; init; }
}

public sealed class AssistantSummaryItem
{
    public required string Label { get; init; }
    public required string Value { get; init; }
}
