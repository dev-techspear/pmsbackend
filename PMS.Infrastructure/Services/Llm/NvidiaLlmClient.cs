using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PMS.Application.Common;
using PMS.Application.DTOs.Assistant;
using PMS.Application.Services.Assistant;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;

namespace PMS.Infrastructure.Services.Llm;

/// <summary>
/// NVIDIA chat-completions client. Logs status, duration and attempt count only.
/// </summary>
public sealed class NvidiaLlmClient : ILlmClient
{
    private readonly HttpClient _http;
    private readonly AssistantOptions _options;
    private readonly ILlmRetryDelay _delay;
    private readonly ILlmClock _clock;
    private readonly LlmCircuitBreaker _circuit;
    private readonly ILogger<NvidiaLlmClient> _logger;

    public NvidiaLlmClient(
        HttpClient http,
        IOptions<AssistantOptions> options,
        ILlmRetryDelay delay,
        ILlmClock clock,
        LlmCircuitBreaker circuit,
        ILogger<NvidiaLlmClient> logger)
    {
        _http = http;
        _options = options.Value;
        _delay = delay;
        _clock = clock;
        _circuit = circuit;
        _logger = logger;
    }

    public async Task<LlmResult> CompleteAsync(LlmRequest request, CancellationToken cancellationToken = default)
    {
        if (_circuit.IsOpen(_clock.UtcNow))
        {
            _logger.LogWarning("NVIDIA chat completion skipped because the circuit is open.");
            throw new LlmClientException(AppConstants.AssistantLlmUnavailableMessage);
        }

        var payload = BuildPayload(request);
        var body = payload.ToJsonString();

        for (var attempt = 1; attempt <= AppConstants.AssistantLlmMaxAttempts; attempt++)
        {
            if (_circuit.IsOpen(_clock.UtcNow))
            {
                _logger.LogWarning(
                    "NVIDIA chat completion skipped because the circuit is open on attempt {Attempt}.",
                    attempt);
                throw new LlmClientException(AppConstants.AssistantLlmUnavailableMessage);
            }

            var started = Stopwatch.StartNew();
            try
            {
                using var message = new HttpRequestMessage(HttpMethod.Post, AppConstants.AssistantLlmChatCompletionsPath)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json"),
                };
                message.Headers.Authorization = new AuthenticationHeaderValue(
                    AppConstants.AssistantLlmAuthScheme,
                    _options.Nvidia.ApiKey);

                using var response = await _http.SendAsync(message, cancellationToken);
                var elapsed = started.ElapsedMilliseconds;
                var status = (int)response.StatusCode;

                if (response.IsSuccessStatusCode)
                {
                    var text = await response.Content.ReadAsStringAsync(cancellationToken);
                    var result = ReadResult(text);
                    _logger.LogInformation(
                        "NVIDIA chat completion completed with status {Status} in {DurationMs} ms on attempt {Attempt}.",
                        status, elapsed, attempt);
                    _circuit.RecordSuccess();
                    return result;
                }

                _logger.LogWarning(
                    "NVIDIA chat completion failed with status {Status} in {DurationMs} ms on attempt {Attempt} of {MaxAttempts}.",
                    status, elapsed, attempt, AppConstants.AssistantLlmMaxAttempts);

                if (!IsRetryable(status))
                    throw new LlmClientException(AppConstants.AssistantLlmRejectedMessage);

                _circuit.RecordFailure(_clock.UtcNow);
                if (attempt == AppConstants.AssistantLlmMaxAttempts || _circuit.IsOpen(_clock.UtcNow))
                    throw new LlmClientException(AppConstants.AssistantLlmUnavailableMessage);

                await _delay.WaitAsync(RetryDelay(attempt, response), cancellationToken);
            }
            catch (LlmClientException)
            {
                throw;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                var elapsed = started.ElapsedMilliseconds;
                _logger.LogWarning(
                    "NVIDIA chat completion timed out in {DurationMs} ms on attempt {Attempt} of {MaxAttempts}.",
                    elapsed, attempt, AppConstants.AssistantLlmMaxAttempts);
                _circuit.RecordFailure(_clock.UtcNow);
                if (attempt == AppConstants.AssistantLlmMaxAttempts || _circuit.IsOpen(_clock.UtcNow))
                    throw new LlmClientException(AppConstants.AssistantLlmUnavailableMessage);
                await _delay.WaitAsync(Backoff(attempt), cancellationToken);
            }
            catch (HttpRequestException)
            {
                var elapsed = started.ElapsedMilliseconds;
                _logger.LogWarning(
                    "NVIDIA chat completion could not connect in {DurationMs} ms on attempt {Attempt} of {MaxAttempts}.",
                    elapsed, attempt, AppConstants.AssistantLlmMaxAttempts);
                _circuit.RecordFailure(_clock.UtcNow);
                if (attempt == AppConstants.AssistantLlmMaxAttempts || _circuit.IsOpen(_clock.UtcNow))
                    throw new LlmClientException(AppConstants.AssistantLlmUnavailableMessage);
                await _delay.WaitAsync(Backoff(attempt), cancellationToken);
            }
        }

        throw new LlmClientException(AppConstants.AssistantLlmUnavailableMessage);
    }

    private JsonObject BuildPayload(LlmRequest request)
    {
        var messages = new JsonArray();
        foreach (var message in request.Messages)
            messages.Add(ToMessage(message));

        var payload = new JsonObject
        {
            ["model"] = _options.Nvidia.Model,
            ["messages"] = messages,
            ["temperature"] = AppConstants.AssistantLlmTemperature,
            ["max_tokens"] = AppConstants.AssistantLlmMaxTokens,
            ["stream"] = AppConstants.AssistantLlmStream,
        };

        if (request.Tools.Count == 0)
            return payload;

        var tools = new JsonArray();
        foreach (var tool in request.Tools)
        {
            JsonNode? parameters;
            try
            {
                parameters = JsonNode.Parse(tool.ParametersJsonSchema);
            }
            catch (JsonException ex)
            {
                throw new LlmClientException(AppConstants.AssistantLlmRejectedMessage, ex);
            }

            tools.Add(new JsonObject
            {
                ["type"] = AppConstants.AssistantLlmToolCallType,
                ["function"] = new JsonObject
                {
                    ["name"] = tool.Name,
                    ["description"] = tool.Description,
                    ["parameters"] = parameters,
                },
            });
        }

        payload["tools"] = tools;
        payload["tool_choice"] = AppConstants.AssistantLlmToolChoiceAuto;
        payload["parallel_tool_calls"] = AppConstants.AssistantLlmParallelToolCalls;
        return payload;
    }

    private static JsonObject ToMessage(LlmMessage message)
    {
        var node = new JsonObject { ["role"] = message.Role };
        if (message.Content != null)
            node["content"] = message.Content;
        if (!string.IsNullOrEmpty(message.Name))
            node["name"] = message.Name;
        if (!string.IsNullOrEmpty(message.ToolCallId))
            node["tool_call_id"] = message.ToolCallId;
        if (message.ToolCalls.Count == 0)
            return node;

        var calls = new JsonArray();
        foreach (var call in message.ToolCalls)
        {
            calls.Add(new JsonObject
            {
                ["id"] = call.Id,
                ["type"] = AppConstants.AssistantLlmToolCallType,
                ["function"] = new JsonObject
                {
                    ["name"] = call.Name,
                    ["arguments"] = call.ArgumentsJson,
                },
            });
        }

        node["tool_calls"] = calls;
        return node;
    }

    private static LlmResult ReadResult(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (!doc.RootElement.TryGetProperty("choices", out var choices)
                || choices.ValueKind != JsonValueKind.Array
                || choices.GetArrayLength() == 0)
            {
                throw new LlmClientException(AppConstants.AssistantLlmInvalidResponseMessage);
            }

            var message = choices[0].GetProperty("message");
            string? content = null;
            if (message.TryGetProperty("content", out var contentNode) && contentNode.ValueKind == JsonValueKind.String)
                content = contentNode.GetString();

            var calls = new List<LlmToolCall>();
            if (message.TryGetProperty("tool_calls", out var toolCalls) && toolCalls.ValueKind == JsonValueKind.Array)
            {
                foreach (var call in toolCalls.EnumerateArray())
                {
                    var function = call.GetProperty("function");
                    calls.Add(new LlmToolCall
                    {
                        Id = call.GetProperty("id").GetString() ?? "",
                        Name = function.GetProperty("name").GetString() ?? "",
                        ArgumentsJson = function.GetProperty("arguments").GetString() ?? "",
                    });
                }
            }

            return new LlmResult { Content = content, ToolCalls = calls };
        }
        catch (LlmClientException)
        {
            throw;
        }
        catch (JsonException ex)
        {
            throw new LlmClientException(AppConstants.AssistantLlmInvalidResponseMessage, ex);
        }
        catch (KeyNotFoundException ex)
        {
            throw new LlmClientException(AppConstants.AssistantLlmInvalidResponseMessage, ex);
        }
    }

    private static bool IsRetryable(int status) =>
        AppConstants.AssistantLlmRetryableStatusCodes.Contains(status);

    private TimeSpan RetryDelay(int attempt, HttpResponseMessage response)
    {
        var retryAfter = response.Headers.RetryAfter;
        if (retryAfter?.Delta is { } delta)
            return Cap(delta);
        if (retryAfter?.Date is { } date)
            return Cap(date - new DateTimeOffset(_clock.UtcNow));
        return Backoff(attempt);
    }

    private static TimeSpan Backoff(int attempt)
    {
        var seconds = Math.Pow(AppConstants.AssistantLlmRetryBaseDelaySeconds, attempt);
        return Cap(TimeSpan.FromSeconds(seconds));
    }

    private static TimeSpan Cap(TimeSpan delay)
    {
        if (delay < TimeSpan.Zero)
            return TimeSpan.Zero;
        var max = TimeSpan.FromSeconds(AppConstants.AssistantLlmRetryMaxDelaySeconds);
        return delay > max ? max : delay;
    }
}
