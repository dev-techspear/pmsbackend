namespace PMS.Application.Common;

/// <summary>The request is valid but clashes with the current state of the data. The API maps it to HTTP 409.</summary>
public class ConflictException : Exception
{
    public ConflictException(string message) : base(message) { }
}
