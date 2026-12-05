using PMS.Application.DTOs.Assistant;
using PMS.Application.DTOs.Responses;

namespace PMS.Application.Services.Interfaces;

public interface IAssistantHistoryService
{
    Task<AssistantSessionResponse> GetSessionAsync(int userId, CancellationToken cancellationToken = default);
    Task<AssistantSessionResponse> ClearSessionAsync(int userId, CancellationToken cancellationToken = default);
    Task AppendAsync(int userId, string role, string content, string? responseType, string? dataJson, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<LlmMessage>> LoadRecentTurnsAsync(int userId, CancellationToken cancellationToken = default);
    Task<int> CountUserMessagesSinceAsync(int userId, DateTime utcFrom, CancellationToken cancellationToken = default);
}
