using System.Text.Json;
using PMS.Application.DTOs.Assistant;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;

namespace PMS.Application.Services.Assistant.Tools;

/// <summary>
/// Schema for the model. The agent intercepts this tool and returns a form response; it never writes.
/// </summary>
public sealed class RequestFormTool : IAssistantTool
{
    public string Name => AppConstants.AssistantToolRequestForm;

    public LlmToolDefinition Definition { get; } = new()
    {
        Name = AppConstants.AssistantToolRequestForm,
        Description = AppConstants.AssistantToolRequestFormDescription,
        ParametersJsonSchema = """
            {"type":"object","additionalProperties":false,"required":["form_type"],"properties":{"form_type":{"type":"string","enum":["create_task","create_project","create_issue","create_tasklist","create_milestone"]}}}
            """,
    };

    public Task<AssistantToolResult> ExecuteAsync(string? argumentsJson, CancellationToken cancellationToken = default)
    {
        // The agent short-circuits this tool into a form response. Direct execution is a no-op error.
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(argumentsJson))
            return Task.FromResult(AssistantToolResult.Fail(AppConstants.AssistantFormUnknownMessage));
        try
        {
            using var doc = JsonDocument.Parse(argumentsJson);
            if (!doc.RootElement.TryGetProperty(AppConstants.AssistantToolArgFormType, out var type)
                || type.ValueKind != JsonValueKind.String)
                return Task.FromResult(AssistantToolResult.Fail(AppConstants.AssistantFormUnknownMessage));
        }
        catch (JsonException)
        {
            return Task.FromResult(AssistantToolResult.Fail(AppConstants.AssistantToolInvalidArgumentsMessage));
        }

        return Task.FromResult(AssistantToolResult.Fail(AppConstants.AssistantFormUnknownMessage));
    }
}
