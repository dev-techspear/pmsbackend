namespace PMS.Application.Services.Assistant;

public sealed class AssistantNotFoundException : Exception
{
    public AssistantNotFoundException(string message) : base(message)
    {
    }
}
