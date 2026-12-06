namespace PMS.Infrastructure.Services.Llm;

public sealed class SystemLlmClock : ILlmClock
{
    public DateTime UtcNow => DateTime.UtcNow;
}
