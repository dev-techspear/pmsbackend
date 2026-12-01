namespace PMS.Application.Services.Assistant;

/// <summary>
/// A provider failure expressed without provider types or response bodies.
/// Callers map it to a user-safe message.
/// </summary>
public sealed class LlmClientException : Exception
{
    public LlmClientException(string message) : base(message)
    {
    }

    public LlmClientException(string message, Exception inner) : base(message, inner)
    {
    }
}
