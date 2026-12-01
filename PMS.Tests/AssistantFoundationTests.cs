using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using PMS.Application.Common;
using PMS.Application.DTOs.Assistant;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;
using PMS.Infrastructure.Data;
using PMS.Tests.Fakes;

namespace PMS.Tests;

public class AssistantFoundationTests
{
    [Fact]
    public void Limits_and_contract_strings_are_the_named_constants()
    {
        Assert.Equal(2000, AppConstants.AssistantMaxMessageLength);
        Assert.Equal(20, AppConstants.AssistantHistoryTurns);
        Assert.Equal(25, AppConstants.AssistantToolResultCap);
        Assert.Equal(5, AppConstants.AssistantMaxToolRounds);
        Assert.Equal(15, AppConstants.AssistantPendingOperationMinutes);
        Assert.Equal(200, AppConstants.AssistantDailyMessageCap);
        Assert.Equal(50, AppConstants.AssistantSessionMessageCap);
        Assert.Equal(10, AppConstants.AssistantRateLimitPermits);
        Assert.Equal(1, AppConstants.AssistantRateLimitWindowMinutes);
        Assert.Equal(new[] { "user", "assistant", "system", "tool" }, new[]
        {
            AppConstants.AssistantRoleUser, AppConstants.AssistantRoleAssistant,
            AppConstants.AssistantRoleSystem, AppConstants.AssistantRoleTool,
        });
        Assert.Equal(new[] { "chat", "form", "confirmation" }, new[]
        {
            AppConstants.AssistantResponseChat, AppConstants.AssistantResponseForm, AppConstants.AssistantResponseConfirmation,
        });
        Assert.Equal(new[] { "submit_form", "confirm", "cancel" }, new[]
        {
            AppConstants.AssistantActionSubmitForm, AppConstants.AssistantActionConfirm, AppConstants.AssistantActionCancel,
        });
        Assert.Equal(
            new[] { "create_task", "create_project", "create_issue", "create_tasklist", "create_milestone" },
            new[]
            {
                AppConstants.AssistantFormCreateTask, AppConstants.AssistantFormCreateProject,
                AppConstants.AssistantFormCreateIssue, AppConstants.AssistantFormCreateTaskList,
                AppConstants.AssistantFormCreateMilestone,
            });
    }

    [Fact]
    public void Llm_client_signature_has_no_provider_types()
    {
        var contract = new[]
        {
            typeof(ILlmClient), typeof(LlmRequest), typeof(LlmMessage), typeof(LlmResult),
            typeof(LlmToolCall), typeof(LlmToolDefinition),
        };
        foreach (var type in contract)
        {
            Assert.DoesNotContain("Nvidia", type.FullName ?? "", StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("OpenAI", type.FullName ?? "", StringComparison.OrdinalIgnoreCase);
            foreach (var method in type.GetMethods())
            {
                Assert.DoesNotContain("Nvidia", method.ReturnType.FullName ?? "", StringComparison.OrdinalIgnoreCase);
                foreach (var parameter in method.GetParameters())
                    Assert.DoesNotContain("Nvidia", parameter.ParameterType.FullName ?? "", StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [Fact]
    public async Task Fake_client_returns_a_scripted_sequence_and_records_what_it_was_sent()
    {
        var fake = new FakeLlmClient()
            .Enqueue(new LlmResult
            {
                ToolCalls = [new LlmToolCall { Id = "call-1", Name = "projects", ArgumentsJson = "{\"scope\":\"mine\"}" }],
            })
            .Enqueue(new LlmResult { Content = "You have one project." });

        var firstRequest = new LlmRequest
        {
            Messages = [new LlmMessage { Role = AppConstants.AssistantRoleUser, Content = "What are my projects?" }],
            Tools = [new LlmToolDefinition { Name = "projects", Description = "List projects", ParametersJsonSchema = "{}" }],
        };
        var secondRequest = new LlmRequest
        {
            Messages =
            [
                new LlmMessage { Role = AppConstants.AssistantRoleUser, Content = "What are my projects?" },
                new LlmMessage { Role = AppConstants.AssistantRoleTool, ToolCallId = "call-1", Content = "[]" },
            ],
        };

        var first = await fake.CompleteAsync(firstRequest);
        var second = await fake.CompleteAsync(secondRequest);

        Assert.Equal("projects", Assert.Single(first.ToolCalls).Name);
        Assert.Equal("{\"scope\":\"mine\"}", first.ToolCalls[0].ArgumentsJson);
        Assert.Equal("You have one project.", second.Content);
        Assert.Equal(2, fake.Sent.Count);
        Assert.Equal("What are my projects?", fake.Sent[0].Messages[0].Content);
        Assert.Equal("projects", Assert.Single(fake.Sent[0].Tools).Name);
        Assert.Equal("call-1", fake.Sent[1].Messages[1].ToolCallId);
        Assert.Equal("[]", fake.Sent[1].Messages[1].Content);
    }

    [Fact]
    public void Example_settings_hold_a_placeholder_key_only()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "PMS.API", "appsettings.Example.json")))
            root = root.Parent;
        Assert.NotNull(root);
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root!.FullName, "PMS.API", "appsettings.Example.json")));
        var nvidia = doc.RootElement.GetProperty("Assistant").GetProperty("Nvidia");
        Assert.False(doc.RootElement.GetProperty("Assistant").GetProperty("Enabled").GetBoolean());
        Assert.Equal("CHANGEME", nvidia.GetProperty("ApiKey").GetString());
        Assert.Equal("CHANGEME", nvidia.GetProperty("Model").GetString());
        Assert.DoesNotContain("nvapi", File.ReadAllText(Path.Combine(root.FullName, "PMS.API", "appsettings.Example.json")), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("GET", "/api/v1/assistant/session")]
    [InlineData("POST", "/api/v1/assistant/chat")]
    [InlineData("DELETE", "/api/v1/assistant/session")]
    public async Task Disabled_assistant_starts_without_a_key_and_its_routes_are_not_found(string method, string path)
    {
        await using var factory = Factory(enabled: false, apiKey: null);
        using var client = factory.CreateClient();
        using var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public void Enabled_assistant_without_a_key_refuses_to_start()
    {
        using var factory = Factory(enabled: true, apiKey: null);
        var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.Contains("Assistant:Nvidia:ApiKey", ex.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Feature_gate_hides_assistant_routes_only_while_the_feature_is_off()
    {
        var hidden = await SendThroughGate(enabled: false, "/api/v1/assistant/chat");
        Assert.Equal(StatusCodes.Status404NotFound, hidden.Status);
        Assert.False(hidden.NextCalled);

        var open = await SendThroughGate(enabled: true, "/api/v1/assistant/chat");
        Assert.True(open.NextCalled);

        var other = await SendThroughGate(enabled: false, "/api/v1/tasks");
        Assert.True(other.NextCalled);
    }

    private static async Task<(int Status, bool NextCalled)> SendThroughGate(bool enabled, string path)
    {
        var context = new DefaultHttpContext { Request = { Path = path } };
        var services = new ServiceCollection();
        services.AddSingleton<IOptions<AssistantOptions>>(Options.Create(new AssistantOptions
        {
            Enabled = enabled,
            Nvidia = new AssistantOptions.NvidiaOptions { ApiKey = enabled ? "from-config" : "" },
        }));
        context.RequestServices = services.BuildServiceProvider();
        var nextCalled = false;
        await PMS.API.Security.AssistantFeatureGate.InvokeAsync(context, _ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });
        return (context.Response.StatusCode, nextCalled);
    }

    private static WebApplicationFactory<Program> Factory(bool enabled, string? apiKey)
    {
        var dbName = Guid.NewGuid().ToString();
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "Server=unused;Database=unused;",
                ["Assistant:Enabled"] = enabled ? "true" : "false",
                ["Assistant:Nvidia:ApiKey"] = apiKey ?? "",
            }));
            builder.ConfigureServices(services =>
            {
                services.RemoveAll(typeof(IDbContextOptionsConfiguration<ApplicationDbContext>));
                services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
                services.AddDbContext<ApplicationDbContext>(o => o.UseInMemoryDatabase(dbName));
            });
        });
    }
}
