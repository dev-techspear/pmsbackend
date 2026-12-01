using PMS.Application.DTOs.Assistant;

namespace PMS.Application.Services.Interfaces;

/// <summary>
/// One chat-completion call. The signature uses only application types, so a caller
/// cannot depend on a provider's SDK.
/// </summary>
public interface ILlmClient
{
    Task<LlmResult> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default);
}
