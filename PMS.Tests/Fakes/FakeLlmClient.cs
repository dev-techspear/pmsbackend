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

    /// <summary>When set, a call stalls for 30 s unless cancelled (a stalled provider).</summary>
    public bool HangUntilCancelled { get; set; }

    public FakeLlmClient Enqueue(LlmResult result)
    {
        _script.Enqueue(result);
        return this;
    }

    public async Task<LlmResult> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default)
    {
        Sent.Add(request);
        if (HangUntilCancelled)
            await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
        if (_script.Count == 0)
            throw new LlmClientException("FakeLlmClient has no scripted reply.");
        return _script.Dequeue();
    }
}
