namespace PMS.Infrastructure.Services.Llm;

public interface ILlmRetryDelay
{
    Task WaitAsync(TimeSpan delay, CancellationToken cancellationToken);
}
