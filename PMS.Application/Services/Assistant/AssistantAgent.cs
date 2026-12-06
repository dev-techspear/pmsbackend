using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PMS.Application.Common;
using PMS.Application.DTOs.Assistant;
using PMS.Application.DTOs.Requests;
using PMS.Application.DTOs.Responses;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;

namespace PMS.Application.Services.Assistant;

public sealed class AssistantAgent : IAssistantAgent
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly Regex HtmlTag = new("<[^>]*>", RegexOptions.Compiled);

    private readonly ILlmClient _llm;
    private readonly IAssistantHistoryService _history;
    private readonly IAssistantToolRegistry _tools;
    private readonly IAssistantFlowEngine _flows;
    private readonly ILogger<AssistantAgent> _logger;
    private readonly AssistantOptions _options;

    public AssistantAgent(
        ILlmClient llm,
        IAssistantHistoryService history,
        IAssistantToolRegistry tools,
        IAssistantFlowEngine flows,
        ILogger<AssistantAgent> logger,
        IOptions<AssistantOptions> options)
    {
        _llm = llm;
        _history = history;
        _tools = tools;
        _flows = flows;
        _logger = logger;
        _options = options.Value;
    }

    public async Task<AssistantChatResponse> ChatAsync(int userId, AssistantChatRequest request, CancellationToken cancellationToken = default)
    {
        var action = request.Action?.Trim();
        if (!string.IsNullOrEmpty(action))
            return await HandleActionAsync(userId, action, request, cancellationToken);

        var message = request.Message?.Trim() ?? "";
        if (message.Length == 0)
        {
            throw new AssistantValidationException(
                AppConstants.AssistantEmptyMessage,
                [new ApiErrorDetail { Field = AppConstants.AssistantChatFieldMessage, Message = AppConstants.AssistantEmptyMessage }]);
        }

        if (message.Length > AppConstants.AssistantMaxMessageLength)
        {
            throw new AssistantValidationException(
                AppConstants.AssistantMessageTooLongMessage,
                [new ApiErrorDetail { Field = AppConstants.AssistantChatFieldMessage, Message = AppConstants.AssistantMessageTooLongMessage }]);
        }

        await EnsureDailyCapAsync(userId, cancellationToken);
        await _history.AppendAsync(userId, AppConstants.AssistantRoleUser, message, null, null, cancellationToken);

        var deadlineSeconds = _options.ChatDeadlineSeconds > 0
            ? _options.ChatDeadlineSeconds
            : AppConstants.AssistantChatDeadlineSeconds;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(deadlineSeconds));

        try
        {
            return await RunLoopAsync(userId, deadline.Token);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            // Our own deadline fired (the caller is still waiting): answer clearly instead of letting the web app time out.
            _logger.LogWarning(ex, "Assistant chat for user {UserId} exceeded its {Seconds} s deadline.", userId, deadlineSeconds);
            throw new AssistantProviderException(AppConstants.AssistantProviderErrorMessage, ex);
        }
        catch (LlmClientException ex)
        {
            _logger.LogWarning(ex, "Assistant provider failed for user {UserId}.", userId);
            throw new AssistantProviderException(AppConstants.AssistantProviderErrorMessage, ex);
        }
    }

    private async Task<AssistantChatResponse> HandleActionAsync(
        int userId,
        string action,
        AssistantChatRequest request,
        CancellationToken cancellationToken)
    {
        await EnsureDailyCapAsync(userId, cancellationToken);
        var note = string.IsNullOrWhiteSpace(request.Message) ? action : request.Message.Trim();
        if (note.Length > AppConstants.AssistantMaxMessageLength)
        {
            throw new AssistantValidationException(
                AppConstants.AssistantMessageTooLongMessage,
                [new ApiErrorDetail { Field = AppConstants.AssistantChatFieldMessage, Message = AppConstants.AssistantMessageTooLongMessage }]);
        }

        await _history.AppendAsync(userId, AppConstants.AssistantRoleUser, note, null, null, cancellationToken);

        return action switch
        {
            AppConstants.AssistantActionSubmitForm => await _flows.SubmitFormAsync(
                userId,
                FormTypeFrom(request.FormData),
                request.FormData,
                cancellationToken),
            AppConstants.AssistantActionConfirm => await _flows.ConfirmAsync(userId, request.OperationId, cancellationToken),
            AppConstants.AssistantActionCancel => await _flows.CancelAsync(userId, request.OperationId, cancellationToken),
            _ => throw new AssistantValidationException(
                AppConstants.AssistantActionUnknownMessage,
                [new ApiErrorDetail { Field = "action", Message = AppConstants.AssistantActionUnknownMessage }]),
        };
    }

    private static string? FormTypeFrom(JsonNode? formData)
    {
        if (formData is JsonObject obj && obj.TryGetPropertyValue(AppConstants.AssistantToolArgFormType, out var node) && node is not null)
            return node.GetValue<string?>();
        return null;
    }

    private async Task EnsureDailyCapAsync(int userId, CancellationToken cancellationToken)
    {
        var used = await _history.CountUserMessagesSinceAsync(userId, DateTime.UtcNow.Date, cancellationToken);
        if (used >= AppConstants.AssistantDailyMessageCap)
        {
            throw new AssistantValidationException(
                AppConstants.AssistantDailyCapMessage,
                [new ApiErrorDetail { Field = AppConstants.AssistantChatFieldMessage, Message = AppConstants.AssistantDailyCapMessage }]);
        }
    }

    private async Task<AssistantChatResponse> RunLoopAsync(int userId, CancellationToken cancellationToken)
    {
        var history = await _history.LoadRecentTurnsAsync(userId, cancellationToken);
        var messages = new List<LlmMessage>
        {
            new() { Role = AppConstants.AssistantRoleSystem, Content = AppConstants.AssistantSystemPrompt },
        };
        messages.AddRange(history);

        var tools = _tools.Definitions;
        AssistantToolResult? lastData = null;
        string? reply = null;

        for (var round = 0; round < AppConstants.AssistantMaxToolRounds; round++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = await _llm.CompleteAsync(new LlmRequest { Messages = messages, Tools = tools }, cancellationToken);

            if (result.ToolCalls.Count > 0)
            {
                foreach (var call in result.ToolCalls)
                {
                    if (call.Name == AppConstants.AssistantToolRequestForm)
                        return await RequestFormFromToolAsync(userId, call.ArgumentsJson, cancellationToken);
                }

                messages.Add(new LlmMessage
                {
                    Role = AppConstants.AssistantRoleAssistant,
                    Content = result.Content,
                    ToolCalls = result.ToolCalls,
                });

                foreach (var call in result.ToolCalls)
                {
                    var toolResult = await _tools.ExecuteAsync(call.Name, call.ArgumentsJson, cancellationToken);
                    if (!toolResult.IsError && toolResult.Kind != null)
                        lastData = toolResult;

                    messages.Add(new LlmMessage
                    {
                        Role = AppConstants.AssistantRoleTool,
                        Name = call.Name,
                        ToolCallId = call.Id,
                        Content = SerializeTool(toolResult),
                    });
                }

                continue;
            }

            reply = PlainText(result.Content);
            break;
        }

        if (reply == null)
            reply = AppConstants.AssistantToolRoundsExhaustedMessage;

        var dataJson = lastData == null ? null : SerializeTool(lastData);
        await _history.AppendAsync(
            userId,
            AppConstants.AssistantRoleAssistant,
            reply,
            AppConstants.AssistantResponseChat,
            dataJson,
            cancellationToken);
        var session = await _history.GetSessionAsync(userId, cancellationToken);

        return new AssistantChatResponse
        {
            SessionId = session.SessionId,
            ResponseType = AppConstants.AssistantResponseChat,
            Response = reply,
            Data = dataJson == null ? null : JsonNode.Parse(dataJson),
        };
    }

    private async Task<AssistantChatResponse> RequestFormFromToolAsync(int userId, string? argumentsJson, CancellationToken cancellationToken)
    {
        string? formType = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(argumentsJson))
            {
                using var doc = JsonDocument.Parse(argumentsJson);
                if (doc.RootElement.TryGetProperty(AppConstants.AssistantToolArgFormType, out var type)
                    && type.ValueKind == JsonValueKind.String)
                    formType = type.GetString();
            }
        }
        catch (JsonException)
        {
            throw new AssistantValidationException(
                AppConstants.AssistantToolInvalidArgumentsMessage,
                [new ApiErrorDetail { Field = AppConstants.AssistantFieldFormType, Message = AppConstants.AssistantToolInvalidArgumentsMessage }]);
        }

        if (string.IsNullOrWhiteSpace(formType))
        {
            throw new AssistantValidationException(
                AppConstants.AssistantFormUnknownMessage,
                [new ApiErrorDetail { Field = AppConstants.AssistantFieldFormType, Message = AppConstants.AssistantFormUnknownMessage }]);
        }

        return await _flows.RequestFormAsync(userId, formType, cancellationToken);
    }

    private static string SerializeTool(AssistantToolResult result)
    {
        if (result.IsError)
            return JsonSerializer.Serialize(new { error = result.Error }, JsonOptions);

        return JsonSerializer.Serialize(new
        {
            kind = result.Kind,
            items = result.Items,
            has_more = result.HasMore,
        }, JsonOptions);
    }

    private static string PlainText(string? content)
    {
        if (string.IsNullOrWhiteSpace(content)) return "";
        return HtmlTag.Replace(content, string.Empty).Trim();
    }
}
