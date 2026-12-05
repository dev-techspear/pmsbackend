using PMS.Application.Common;

namespace PMS.Application.Services.Assistant;

public sealed class AssistantValidationException : Exception
{
    public AssistantValidationException(string message, IReadOnlyList<ApiErrorDetail> details)
        : base(message)
    {
        Details = details;
    }

    public IReadOnlyList<ApiErrorDetail> Details { get; }
}
