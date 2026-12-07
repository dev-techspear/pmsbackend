namespace PMS.Application.Common;

/// <summary>A request the caller can fix (missing or inconsistent fields). The API maps it to HTTP 400 with every problem listed.</summary>
public class RequestValidationException : Exception
{
    public IReadOnlyList<string> Errors { get; }

    public RequestValidationException(IReadOnlyList<string> errors) : base(string.Join(" ", errors))
    {
        Errors = errors;
    }
}
