namespace PMS.Application.Common;

public sealed class ApiError
{
    public required string Code { get; init; }
    public required string Message { get; init; }
    public IReadOnlyList<ApiErrorDetail> Details { get; init; } = [];
}

public sealed class ApiErrorDetail
{
    public required string Field { get; init; }
    public required string Message { get; init; }
}

public sealed class ApiErrorEnvelope
{
    public required ApiError Error { get; init; }

    public static ApiErrorEnvelope Of(string code, string message, IEnumerable<ApiErrorDetail>? details = null) =>
        new()
        {
            Error = new ApiError
            {
                Code = code,
                Message = message,
                Details = details?.ToList() ?? [],
            },
        };
}
