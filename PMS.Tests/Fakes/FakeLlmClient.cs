using PMS.Application.DTOs.Assistant;
using PMS.Application.Services.Assistant;
using PMS.Application.Services.Interfaces;

namespace PMS.Tests.Fakes;

/// <summary>
/// Scripted stand-in for <see cref="ILlmClient"/>. Tests enqueue replies; nothing here calls a network.
/// </summary>
public sealed class FakeLlmClient : ILlmClient
{
    private readonly Queue<LlmResult> _script = new();

    public List<LlmRequest> Sent { get; } = [];

    public FakeLlmClient Enqueue(LlmResult result)
    {
        _script.Enqueue(result);
        return this;
    }

    public Task<LlmResult> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default)
    {
        Sent.Add(request);
        if (_script.Count == 0)
            throw new LlmClientException("FakeLlmClient has no scripted reply.");
        return Task.FromResult(_script.Dequeue());
    }
}
