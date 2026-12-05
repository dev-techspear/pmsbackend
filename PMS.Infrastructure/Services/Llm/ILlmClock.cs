namespace PMS.Infrastructure.Services.Llm;

public interface ILlmClock
{
    DateTime UtcNow { get; }
}
