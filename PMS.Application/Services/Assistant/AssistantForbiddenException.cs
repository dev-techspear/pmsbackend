namespace PMS.Application.Services.Assistant;

public sealed class AssistantForbiddenException : Exception
{
    public AssistantForbiddenException(string message) : base(message)
    {
    }
}
