using PMS.Application.DTOs.Requests;
using PMS.Application.DTOs.Responses;

namespace PMS.Application.Services.Interfaces;

public interface IAssistantAgent
{
    Task<AssistantChatResponse> ChatAsync(int userId, AssistantChatRequest request, CancellationToken cancellationToken = default);
}
