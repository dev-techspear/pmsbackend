using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PMS.Application.Common;
using PMS.Application.DTOs.Assistant;
using PMS.Application.Services.Assistant;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;
using PMS.Infrastructure.Data;
using PMS.Infrastructure.Services.Llm;

namespace PMS.Tests;

public class NvidiaLlmClientTests
{
    private const string ApiKey = "test-key-not-a-secret-value";
    private const string Prompt = "secret-prompt-text";
    private const string Reply = "secret-reply-text";

    [Fact]
    public async Task A_text_reply_is_mapped_and_the_request_uses_the_constants()
    {
        var handler = new QueueHandler();
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.OK, ReplyBody(Reply)));
        var log = new ListLogger();
        var client = Client(handler, log);

        var result = await client.CompleteAsync(Ask(Prompt));

        Assert.Equal(Reply, result.Content);
        Assert.Empty(result.ToolCalls);
        using var sent = JsonDocument.Parse(Assert.Single(handler.Bodies));
        Assert.Equal("test-model", sent.RootElement.GetProperty("model").GetString());
        Assert.Equal(AppConstants.AssistantLlmTemperature, sent.RootElement.GetProperty("temperature").GetDouble());
        Assert.Equal(AppConstants.AssistantLlmMaxTokens, sent.RootElement.GetProperty("max_tokens").GetInt32());
        Assert.Equal(AppConstants.AssistantLlmStream, sent.RootElement.GetProperty("stream").GetBoolean());
        Assert.Equal(Prompt, sent.RootElement.GetProperty("messages")[0].GetProperty("content").GetString());
        Assert.Equal(AppConstants.AssistantLlmAuthScheme + " " + ApiKey, handler.Authorizations.Single());
        Assert.DoesNotContain(log.Lines, line => line.Contains(ApiKey, StringComparison.Ordinal) || line.Contains(Prompt, StringComparison.Ordinal) || line.Contains(Reply, StringComparison.Ordinal));
        Assert.Contains(log.Lines, line => line.Contains("status", StringComparison.OrdinalIgnoreCase) && line.Contains("attempt", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_tool_call_is_mapped()
    {
        var handler = new QueueHandler();
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.OK, """
            {"choices":[{"message":{"role":"assistant","content":null,"tool_calls":[{"id":"call-1","type":"function","function":{"name":"projects","arguments":"{\"scope\":\"mine\"}"}}]}}]}
            """));
        var client = Client(handler, new ListLogger());

        var result = await client.CompleteAsync(Ask(Prompt, withTool: true));

        var call = Assert.Single(result.ToolCalls);
        Assert.Equal("call-1", call.Id);
        Assert.Equal("projects", call.Name);
        Assert.Equal("{\"scope\":\"mine\"}", call.ArgumentsJson);
        using var sent = JsonDocument.Parse(Assert.Single(handler.Bodies));
        Assert.Equal(AppConstants.AssistantLlmToolChoiceAuto, sent.RootElement.GetProperty("tool_choice").GetString());
        Assert.Equal(AppConstants.AssistantLlmToolCallType, sent.RootElement.GetProperty("tools")[0].GetProperty("type").GetString());
        Assert.Equal(AppConstants.AssistantLlmParallelToolCalls, sent.RootElement.GetProperty("parallel_tool_calls").GetBoolean());
    }

    [Fact]
    public async Task A_retryable_status_is_retried_then_succeeds_and_retry_after_is_capped()
    {
        var handler = new QueueHandler();
        handler.Enqueue(_ => Status(HttpStatusCode.TooManyRequests, "99999"));
        handler.Enqueue(_ => JsonResponse(HttpStatusCode.OK, ReplyBody(Reply)));
        var delay = new RecordingDelay();
        var client = Client(handler, new ListLogger(), delay);

        var result = await client.CompleteAsync(Ask(Prompt));

        Assert.Equal(Reply, result.Content);
        Assert.Equal(2, handler.Calls);
        Assert.Equal(TimeSpan.FromSeconds(AppConstants.AssistantLlmRetryMaxDelaySeconds), Assert.Single(delay.Waits));
    }

    [Fact]
    public async Task Repeated_server_errors_stop_at_the_attempt_cap()
    {
        var handler = new QueueHandler();
        for (var i = 0; i < AppConstants.AssistantLlmMaxAttempts; i++)
            handler.Enqueue(_ => Status(HttpStatusCode.ServiceUnavailable));
        var client = Client(handler, new ListLogger());

        var ex = await Assert.ThrowsAsync<LlmClientException>(() => client.CompleteAsync(Ask(Prompt)));

        Assert.Equal(AppConstants.AssistantLlmUnavailableMessage, ex.Message);
        Assert.Equal(AppConstants.AssistantLlmMaxAttempts, handler.Calls);
    }

    [Fact]
    public async Task Unauthorized_is_not_retried()
    {
        var handler = new QueueHandler();
        handler.Enqueue(_ => Status(HttpStatusCode.Unauthorized));
        var delay = new RecordingDelay();
        var client = Client(handler, new ListLogger(), delay);

        var ex = await Assert.ThrowsAsync<LlmClientException>(() => client.CompleteAsync(Ask(Prompt)));

        Assert.Equal(AppConstants.AssistantLlmRejectedMessage, ex.Message);
        Assert.Equal(1, handler.Calls);
        Assert.Empty(delay.Waits);
        Assert.DoesNotContain(ApiKey, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Invalid_json_becomes_a_client_exception()
    {
        var handler = new QueueHandler();
        handler.Enqueue(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("not-json", Encoding.UTF8, "application/json"),
        });
        var client = Client(handler, new ListLogger());

        var ex = await Assert.ThrowsAsync<LlmClientException>(() => client.CompleteAsync(Ask(Prompt)));

        Assert.Equal(AppConstants.AssistantLlmInvalidResponseMessage, ex.Message);
        Assert.IsAssignableFrom<JsonException>(ex.InnerException);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task A_timeout_is_retried_then_reported_as_unavailable()
    {
        var handler = new QueueHandler();
        var client = Client(handler, new ListLogger());

        var ex = await Assert.ThrowsAsync<LlmClientException>(() => client.CompleteAsync(Ask(Prompt)));

        Assert.Equal(AppConstants.AssistantLlmUnavailableMessage, ex.Message);
        Assert.Equal(AppConstants.AssistantLlmMaxAttempts, handler.Calls);
    }

    [Fact]
    public async Task The_circuit_opens_after_the_failure_threshold_and_stops_calling()
    {
        var handler = new QueueHandler();
        for (var i = 0; i < AppConstants.AssistantLlmCircuitFailures; i++)
            handler.Enqueue(_ => Status(HttpStatusCode.ServiceUnavailable));
        var client = Client(handler, new ListLogger());

        await Assert.ThrowsAsync<LlmClientException>(() => client.CompleteAsync(Ask(Prompt)));
        await Assert.ThrowsAsync<LlmClientException>(() => client.CompleteAsync(Ask(Prompt)));
        var before = handler.Calls;
        await Assert.ThrowsAsync<LlmClientException>(() => client.CompleteAsync(Ask(Prompt)));

        Assert.Equal(AppConstants.AssistantLlmCircuitFailures, before);
        Assert.Equal(before, handler.Calls);
    }

    [Fact]
    public async Task The_client_is_registered_in_the_application()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "Server=unused;Database=unused;",
                ["Assistant:Enabled"] = "true",
                ["Assistant:Nvidia:ApiKey"] = "from-config",
                ["Assistant:Nvidia:BaseUrl"] = "https://llm.test/v1",
                ["Assistant:Nvidia:Model"] = "test-model",
            }));
            builder.ConfigureServices(services =>
            {
                var name = Guid.NewGuid().ToString();
                services.RemoveAll(typeof(IDbContextOptionsConfiguration<ApplicationDbContext>));
                services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
                services.AddDbContext<ApplicationDbContext>(o => o.UseInMemoryDatabase(name));
            });
        });

        using var scope = factory.Services.CreateScope();
        var client = scope.ServiceProvider.GetRequiredService<ILlmClient>();
        Assert.IsType<NvidiaLlmClient>(client);
    }

    private static NvidiaLlmClient Client(QueueHandler handler, ListLogger log, RecordingDelay? delay = null)
    {
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://llm.test/v1/") };
        var options = Options.Create(new AssistantOptions
        {
            Enabled = true,
            Nvidia = new AssistantOptions.NvidiaOptions
            {
                BaseUrl = "https://llm.test/v1",
                Model = "test-model",
                ApiKey = ApiKey,
                TimeoutSeconds = AppConstants.AssistantLlmTimeoutSeconds,
            },
        });
        return new NvidiaLlmClient(http, options, delay ?? new RecordingDelay(), new SystemLlmClock(), new LlmCircuitBreaker(), log);
    }

    private static LlmRequest Ask(string prompt, bool withTool = false) => new()
    {
        Messages = [new LlmMessage { Role = AppConstants.AssistantRoleUser, Content = prompt }],
        Tools = withTool
            ? [new LlmToolDefinition { Name = "projects", Description = "List projects", ParametersJsonSchema = """{"type":"object"}""" }]
            : [],
    };

    private static string ReplyBody(string text) =>
        "{\"choices\":[{\"message\":{\"role\":\"" + AppConstants.AssistantRoleAssistant + "\",\"content\":\"" + text + "\"}}]}";

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, string json) => new(status)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
    };

    private static HttpResponseMessage Status(HttpStatusCode status, string? retryAfter = null)
    {
        var response = new HttpResponseMessage(status) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
        if (retryAfter != null)
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(int.Parse(retryAfter, System.Globalization.CultureInfo.InvariantCulture)));
        return response;
    }

    private sealed class QueueHandler : HttpMessageHandler
    {
        private readonly Queue<Func<HttpRequestMessage, HttpResponseMessage>> _responses = new();
        public List<string> Bodies { get; } = [];
        public List<string> Authorizations { get; } = [];
        public int Calls { get; private set; }

        public void Enqueue(Func<HttpRequestMessage, HttpResponseMessage> response) => _responses.Enqueue(response);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Bodies.Add(request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancellationToken));
            Authorizations.Add(request.Headers.Authorization?.ToString() ?? "");
            if (_responses.Count == 0)
                throw new TaskCanceledException("timed out");
            return _responses.Dequeue()(request);
        }
    }

    private sealed class RecordingDelay : ILlmRetryDelay
    {
        public List<TimeSpan> Waits { get; } = [];
        public Task WaitAsync(TimeSpan delay, CancellationToken cancellationToken)
        {
            Waits.Add(delay);
            return Task.CompletedTask;
        }
    }

    private sealed class ListLogger : ILogger<NvidiaLlmClient>
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(formatter(state, exception));
    }
}
