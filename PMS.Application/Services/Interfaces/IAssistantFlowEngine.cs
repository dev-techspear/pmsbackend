using System.Text.Json.Nodes;
using PMS.Application.DTOs.Responses;

namespace PMS.Application.Services.Interfaces;

public interface IAssistantFlowEngine
{
    IReadOnlyList<string> FormTypes { get; }
    Task<AssistantChatResponse> RequestFormAsync(int userId, string formType, CancellationToken cancellationToken = default);
    Task<AssistantChatResponse> SubmitFormAsync(int userId, string? formType, JsonNode? formData, CancellationToken cancellationToken = default);
    Task<AssistantChatResponse> ConfirmAsync(int userId, string? operationId, CancellationToken cancellationToken = default);
    Task<AssistantChatResponse> CancelAsync(int userId, string? operationId, CancellationToken cancellationToken = default);
}
