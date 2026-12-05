namespace PMS.Application.Services.Assistant;

/// <summary>
/// A provider failure that already saved the user message. Maps to INTERNAL_ERROR for the client.
/// </summary>
public sealed class AssistantProviderException : Exception
{
    public AssistantProviderException(string message, Exception? inner = null) : base(message, inner)
    {
    }
}
