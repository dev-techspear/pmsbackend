using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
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
    private readonly ILogger<AssistantAgent> _logger;

    public AssistantAgent(
        ILlmClient llm,
        IAssistantHistoryService history,
        IAssistantToolRegistry tools,
        ILogger<AssistantAgent> logger)
    {
        _llm = llm;
        _history = history;
        _tools = tools;
        _logger = logger;
    }

    public async Task<AssistantChatResponse> ChatAsync(int userId, AssistantChatRequest request, CancellationToken cancellationToken = default)
    {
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

        var dayStart = DateTime.UtcNow.Date;
        var used = await _history.CountUserMessagesSinceAsync(userId, dayStart, cancellationToken);
        if (used >= AppConstants.AssistantDailyMessageCap)
        {
            throw new AssistantValidationException(
                AppConstants.AssistantDailyCapMessage,
                [new ApiErrorDetail { Field = AppConstants.AssistantChatFieldMessage, Message = AppConstants.AssistantDailyCapMessage }]);
        }

        await _history.AppendAsync(userId, AppConstants.AssistantRoleUser, message, null, null, cancellationToken);

        try
        {
            return await RunLoopAsync(userId, cancellationToken);
        }
        catch (LlmClientException ex)
        {
            _logger.LogWarning(ex, "Assistant provider failed for user {UserId}.", userId);
            throw new AssistantProviderException(AppConstants.AssistantProviderErrorMessage, ex);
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
