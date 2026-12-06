namespace PMS.Infrastructure.Services.Llm;

public sealed class LlmRetryDelay : ILlmRetryDelay
{
    public Task WaitAsync(TimeSpan delay, CancellationToken cancellationToken) =>
        Task.Delay(delay, cancellationToken);
}
