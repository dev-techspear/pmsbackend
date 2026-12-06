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
using PMS.Application.Common.Interfaces;
using PMS.Application.DTOs.Assistant;
using PMS.Application.Services.Assistant;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;
using PMS.Domain.Entities;
using PMS.Infrastructure.Data;
using PMS.Tests.Fakes;
using Task = System.Threading.Tasks.Task;

namespace PMS.Tests;

public class AssistantChatTests
{
    [Fact]
    public async Task A_scripted_tool_round_saves_both_messages_and_matches_the_contract()
    {
        await using var host = await Host.StartAsync();
        host.Llm.Enqueue(new LlmResult
        {
            ToolCalls =
            [
                new LlmToolCall
                {
                    Id = "call-1",
                    Name = AppConstants.AssistantToolMyDetails,
                    ArgumentsJson = "{}",
                },
            ],
        });
        host.Llm.Enqueue(new LlmResult { Content = "You are the signed-in user." });

        var response = await host.PostAsync(host.Alpha, new { message = "Who am I?" });
        Assert.Equal(HttpStatusCode.OK, response.Status);
        Assert.Equal(AppConstants.AssistantResponseChat, response.Data.GetProperty("response_type").GetString());
        Assert.Equal("You are the signed-in user.", response.Data.GetProperty("response").GetString());
        Assert.True(response.Data.GetProperty("session_id").GetInt32() > 0);
        Assert.Contains("\"response_type\"", response.Body);
        Assert.DoesNotContain("<", response.Data.GetProperty("response").GetString());

        Assert.Equal(2, host.Llm.Sent.Count);
        Assert.Equal(AppConstants.AssistantRoleSystem, host.Llm.Sent[0].Messages[0].Role);
        Assert.Contains(AppConstants.AssistantSystemPrompt, host.Llm.Sent[0].Messages[0].Content);
        Assert.Contains(host.Llm.Sent[1].Messages, m => m.Role == AppConstants.AssistantRoleTool);

        var session = await host.GetSessionAsync(host.Alpha);
        Assert.Equal(2, session.Messages.GetArrayLength());
        Assert.Equal("Who am I?", session.Messages[0].GetProperty("content").GetString());
        Assert.Equal(AppConstants.AssistantRoleUser, session.Messages[0].GetProperty("role").GetString());
        Assert.Equal("You are the signed-in user.", session.Messages[1].GetProperty("content").GetString());
        Assert.Equal(AppConstants.AssistantResponseChat, session.Messages[1].GetProperty("response_type").GetString());
    }

    [Fact]
    public async Task Empty_and_oversized_messages_are_validation_errors()
    {
        await using var host = await Host.StartAsync();

        var empty = await host.PostAsync(host.Alpha, new { message = "   " });
        Assert.Equal(HttpStatusCode.BadRequest, empty.Status);
        Assert.Equal(AppConstants.ErrorCodeValidationError, empty.Error.GetProperty("code").GetString());
        Assert.Equal(AppConstants.AssistantChatFieldMessage, empty.Error.GetProperty("details")[0].GetProperty("field").GetString());
        Assert.Empty(host.Llm.Sent);

        var tooLong = await host.PostAsync(host.Alpha, new { message = new string('x', AppConstants.AssistantMaxMessageLength + 1) });
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.Status);
        Assert.Equal(AppConstants.ErrorCodeValidationError, tooLong.Error.GetProperty("code").GetString());
        Assert.Empty(host.Llm.Sent);
    }

    [Fact]
    public async Task A_stalled_provider_ends_at_the_deadline_with_a_clear_error_and_keeps_the_user_message()
    {
        await using var host = await Host.StartAsync(chatDeadlineSeconds: 1);
        host.Llm.HangUntilCancelled = true;

        var started = DateTime.UtcNow;
        var response = await host.PostAsync(host.Alpha, new { message = "anyone there?" });
        var elapsed = DateTime.UtcNow - started;

        Assert.Equal(HttpStatusCode.InternalServerError, response.Status);
        Assert.Equal(AppConstants.AssistantProviderErrorMessage, response.Error.GetProperty("message").GetString());
        Assert.True(elapsed < TimeSpan.FromSeconds(10), $"took {elapsed.TotalSeconds:F1}s; the deadline should have ended it in about 1s");

        var session = await host.GetSessionAsync(host.Alpha);
        Assert.Equal("anyone there?", session.Messages[0].GetProperty("content").GetString());
    }

    [Fact]
    public async Task A_provider_error_is_internal_error_and_still_saves_the_user_message()
    {
        await using var host = await Host.StartAsync();
        // No enqueued reply → FakeLlmClient throws LlmClientException.

        var response = await host.PostAsync(host.Alpha, new { message = "hello provider" });
        Assert.Equal(HttpStatusCode.InternalServerError, response.Status);
        Assert.Equal(AppConstants.ErrorCodeInternalError, response.Error.GetProperty("code").GetString());
        Assert.Equal(AppConstants.AssistantProviderErrorMessage, response.Error.GetProperty("message").GetString());

        var session = await host.GetSessionAsync(host.Alpha);
        Assert.Equal("hello provider", Assert.Single(session.Messages.EnumerateArray()).GetProperty("content").GetString());
    }

    [Fact]
    public async Task The_tool_round_cap_stops_the_loop()
    {
        await using var host = await Host.StartAsync();
        for (var i = 0; i < AppConstants.AssistantMaxToolRounds; i++)
        {
            host.Llm.Enqueue(new LlmResult
            {
                ToolCalls =
                [
                    new LlmToolCall
                    {
                        Id = "c" + i.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        Name = AppConstants.AssistantToolMyDetails,
                        ArgumentsJson = "{}",
                    },
                ],
            });
        }

        var response = await host.PostAsync(host.Alpha, new { message = "keep going" });
        Assert.Equal(HttpStatusCode.OK, response.Status);
        Assert.Equal(AppConstants.AssistantToolRoundsExhaustedMessage, response.Data.GetProperty("response").GetString());
        Assert.Equal(AppConstants.AssistantMaxToolRounds, host.Llm.Sent.Count);
    }

    [Fact]
    public async Task Rate_limit_is_partitioned_per_user()
    {
        await using var host = await Host.StartAsync();
        for (var i = 0; i < AppConstants.AssistantRateLimitPermits; i++)
        {
            host.Llm.Enqueue(new LlmResult { Content = "ok" });
            Assert.Equal(HttpStatusCode.OK, (await host.PostAsync(host.Alpha, new { message = "a" + i })).Status);
        }

        var sentAfterQuota = host.Llm.Sent.Count;
        var limited = await host.PostAsync(host.Alpha, new { message = "too many" });
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.Status);
        Assert.Equal(AppConstants.ErrorCodeRateLimited, limited.Error.GetProperty("code").GetString());
        Assert.Equal(sentAfterQuota, host.Llm.Sent.Count);

        host.Llm.Enqueue(new LlmResult { Content = "beta ok" });
        var other = await host.PostAsync(host.Beta, new { message = "beta still works" });
        Assert.Equal(HttpStatusCode.OK, other.Status);
        Assert.Equal("beta ok", other.Data.GetProperty("response").GetString());
        Assert.Equal(sentAfterQuota + 1, host.Llm.Sent.Count);
    }

    [Fact]
    public async Task The_daily_cap_blocks_further_user_messages()
    {
        await using var host = await Host.StartAsync();
        using (var scope = host.Factory.Services.CreateScope())
        {
            var history = scope.ServiceProvider.GetRequiredService<IAssistantHistoryService>();
            for (var i = 0; i < AppConstants.AssistantDailyMessageCap; i++)
                await history.AppendAsync(host.AlphaId, AppConstants.AssistantRoleUser, "seed-" + i, null, null);
        }

        var blocked = await host.PostAsync(host.Alpha, new { message = "one more" });
        Assert.Equal(HttpStatusCode.BadRequest, blocked.Status);
        Assert.Equal(AppConstants.AssistantDailyCapMessage, blocked.Error.GetProperty("message").GetString());
        Assert.Empty(host.Llm.Sent);
    }

    [Fact]
    public async Task Model_html_is_stripped_from_the_response()
    {
        await using var host = await Host.StartAsync();
        host.Llm.Enqueue(new LlmResult { Content = "<b>Hi</b> there" });

        var response = await host.PostAsync(host.Alpha, new { message = "say hi" });
        Assert.Equal(HttpStatusCode.OK, response.Status);
        Assert.Equal("Hi there", response.Data.GetProperty("response").GetString());
    }

    private sealed class Host : IAsyncDisposable
    {
        public required WebApplicationFactory<Program> Factory { get; init; }
        public required HttpClient Client { get; init; }
        public required FakeLlmClient Llm { get; init; }
        public required string Alpha { get; init; }
        public required string Beta { get; init; }
        public required int AlphaId { get; init; }

        public static async Task<Host> StartAsync(int? chatDeadlineSeconds = null)
        {
            var llm = new FakeLlmClient();
            var dbName = Guid.NewGuid().ToString();
            var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = "Server=unused;Database=unused;",
                    ["Assistant:Enabled"] = "true",
                    ["Assistant:Nvidia:ApiKey"] = "from-config",
                    ["Assistant:ChatDeadlineSeconds"] = (chatDeadlineSeconds ?? AppConstants.AssistantChatDeadlineSeconds).ToString(),
                }));
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll(typeof(IDbContextOptionsConfiguration<ApplicationDbContext>));
                    services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
                    services.AddDbContext<ApplicationDbContext>(o => o.UseInMemoryDatabase(dbName));
                    services.RemoveAll<ILlmClient>();
                    services.AddSingleton<ILlmClient>(llm);
                });
            });

            string alpha;
            string beta;
            int alphaId;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var tokens = scope.ServiceProvider.GetRequiredService<ITokenService>();
                var active = await db.UserStatuses.FirstAsync(s => s.Name == "Active");
                var role = new Role
                {
                    Name = "ChatUsers",
                    Description = "x",
                    Permissions = "{\"" + AppConstants.PermAssistantUse + "\":true,\"proj-view\":true,\"task-view\":true}",
                };
                db.Roles.Add(role);
                await db.SaveChangesAsync();
                var first = TestSupport.NewUser("alpha@chat.test", role.Id, active.Id);
                var second = TestSupport.NewUser("beta@chat.test", role.Id, active.Id);
                db.Users.AddRange(first, second);
                await db.SaveChangesAsync();
                alpha = tokens.GenerateAccessToken(first);
                beta = tokens.GenerateAccessToken(second);
                alphaId = first.Id;
            }

            return new Host
            {
                Factory = factory,
                Client = factory.CreateClient(),
                Llm = llm,
                Alpha = alpha,
                Beta = beta,
                AlphaId = alphaId,
            };
        }

        public async Task<ChatBody> PostAsync(string token, object body)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/assistant/chat")
            {
                Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"),
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var response = await Client.SendAsync(request);
            var text = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.TryGetProperty("error", out var error))
                return new ChatBody(response.StatusCode, text, default, error.Clone());
            return new ChatBody(response.StatusCode, text, doc.RootElement.GetProperty("data").Clone(), default);
        }

        public async Task<SessionBody> GetSessionAsync(string token)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/assistant/session");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var response = await Client.SendAsync(request);
            var text = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(text);
            var data = doc.RootElement.GetProperty("data");
            return new SessionBody(data.GetProperty("messages").Clone());
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await Factory.DisposeAsync();
        }
    }

    private sealed record ChatBody(HttpStatusCode Status, string Body, JsonElement Data, JsonElement Error);
    private sealed record SessionBody(JsonElement Messages);
}
