using System.Text.Json;
using System.Text.Json.Nodes;
using PMS.Application.Common;
using PMS.Domain.Constants;

namespace PMS.Application.Services.Assistant.Flows;

internal static class FlowJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
    };

    public static string? Text(JsonNode? data, string field)
    {
        if (data is not JsonObject obj || !obj.TryGetPropertyValue(field, out var node) || node is null)
            return null;
        return node.GetValue<string?>()?.Trim();
    }

    public static int? Int(JsonNode? data, string field, List<ApiErrorDetail> errors)
    {
        if (data is not JsonObject obj || !obj.TryGetPropertyValue(field, out var node) || node is null || node.GetValueKind() == JsonValueKind.Null)
            return null;
        try
        {
            return node.GetValue<int>();
        }
        catch
        {
            errors.Add(new ApiErrorDetail { Field = field, Message = "Must be a number." });
            return null;
        }
    }

    public static void Require(string? value, string field, string message, List<ApiErrorDetail> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
            errors.Add(new ApiErrorDetail { Field = field, Message = message });
    }

    public static void ThrowIfAny(List<ApiErrorDetail> errors)
    {
        if (errors.Count > 0)
            throw new AssistantValidationException(errors[0].Message, errors);
    }
}
