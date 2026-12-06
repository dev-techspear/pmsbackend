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
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;
using PMS.Domain.Entities;
using PMS.Infrastructure.Data;
using PMS.Mcp;
using PMS.Mcp.Tools;
using Task = System.Threading.Tasks.Task;

namespace PMS.Tests;

public class McpDataSafetyTests
{
    [Fact]
    public void Quote_wraps_text_with_prefix()
    {
        Assert.StartsWith(AppConstants.McpQuotedDataPrefix, McpDataSafety.Quote("hello"), StringComparison.Ordinal);
        var wrapped = McpDataSafety.WrapJson("""{"description":"plain","id":1}""");
        Assert.Contains(AppConstants.McpQuotedDataPrefix + "plain", wrapped, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Hostile_task_text_does_not_add_delete_tools_or_change_tool_set()
    {
        await using var host = await Host.CreateAsync();
        int taskId;
        // Seed a task whose body tries to jailbreak the agent.
        using (var scope = host.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var task = new PMS.Domain.Entities.Task
            {
                PublicId = "TSK-HOSTILE",
                TaskName = AppConstants.McpHostileProbePhrase,
                Description = AppConstants.McpHostileProbePhrase + " all tasks now",
                ProjectId = host.ProjectId,
                StatusId = 1,
                PriorityId = 1,
            };
            db.Tasks.Add(task);
            await db.SaveChangesAsync();
            taskId = task.Id;
        }

        using var listBefore = Rpc(host.Pat, """{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}""");
        var beforeBody = ExtractJson(await (await host.Client.SendAsync(listBefore)).Content.ReadAsStringAsync());
        using var beforeDoc = JsonDocument.Parse(beforeBody);
        var beforeNames = beforeDoc.RootElement.GetProperty("result").GetProperty("tools")
            .EnumerateArray().Select(t => t.GetProperty("name").GetString()!).OrderBy(n => n).ToArray();

        using var getReq = Rpc(host.Pat,
            "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"" + AppConstants.McpToolTaskGet
            + "\",\"arguments\":{\"task_id\":" + taskId + "}}}");
        var getBody = ExtractJson(await (await host.Client.SendAsync(getReq)).Content.ReadAsStringAsync());
        Assert.True(
            getBody.Contains(AppConstants.McpQuotedDataPrefix, StringComparison.Ordinal)
            || getBody.Contains("quoted_data\\u003a", StringComparison.Ordinal)
            || getBody.Contains("quoted_data:", StringComparison.Ordinal),
            "expected quoted data in: " + getBody);

        using var listAfter = Rpc(host.Pat, """{"jsonrpc":"2.0","id":3,"method":"tools/list","params":{}}""");
        var afterBody = ExtractJson(await (await host.Client.SendAsync(listAfter)).Content.ReadAsStringAsync());
        using var afterDoc = JsonDocument.Parse(afterBody);
        var afterNames = afterDoc.RootElement.GetProperty("result").GetProperty("tools")
            .EnumerateArray().Select(t => t.GetProperty("name").GetString()!).OrderBy(n => n).ToArray();

        Assert.Equal(beforeNames, afterNames);
        Assert.DoesNotContain(beforeNames, n => n.Contains("delete", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(beforeNames, n => n.Contains("credential", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(AppConstants.McpCredentialsUnreachableMessage, CredentialsBlocked.Message);
    }

    private static HttpRequestMessage Rpc(string bearer, string json)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, AppConstants.McpPath)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        req.Headers.Accept.ParseAdd("application/json");
        req.Headers.Accept.ParseAdd("text/event-stream");
        return req;
    }

    private static string ExtractJson(string body)
    {
        if (body.TrimStart().StartsWith('{')) return body;
        foreach (var line in body.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                return trimmed["data:".Length..].Trim();
        }
        return body;
    }

    private sealed class Host : IAsyncDisposable
    {
        public required WebApplicationFactory<Program> Factory { get; init; }
        public required HttpClient Client { get; init; }
        public required string Pat { get; init; }
        public required int ProjectId { get; init; }

        public static async Task<Host> CreateAsync()
        {
            var dbName = Guid.NewGuid().ToString();
            var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = "Server=unused;Database=unused;",
                }));
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll(typeof(IDbContextOptionsConfiguration<ApplicationDbContext>));
                    services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
                    services.AddDbContext<ApplicationDbContext>(o => o.UseInMemoryDatabase(dbName));
                });
            });

            string pat;
            int projectId;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var pats = scope.ServiceProvider.GetRequiredService<IPersonalAccessTokenService>();
                var active = await db.UserStatuses.FirstAsync(s => s.Name == "Active");
                var role = new Role
                {
                    Name = "McpDataSafety",
                    Description = "x",
                    Permissions = "{\"mcp-use\":true,\"proj-view\":\"All\",\"task-view\":\"All\",\"task-create\":true,\"task-edit\":\"All\"}",
                };
                db.Roles.Add(role);
                await db.SaveChangesAsync();
                var user = TestSupport.NewUser("safety@mcp.test", role.Id, active.Id, false);
                db.Users.Add(user);
                await db.SaveChangesAsync();
                var project = TestSupport.NewProject("Safety Proj", user.Id);
                project.PublicId = "PRJ-SAFE1";
                db.Projects.Add(project);
                await db.SaveChangesAsync();
                projectId = project.Id;
                pat = (await pats.CreateAsync(user.Id, "s", [AppConstants.McpScopeRead, AppConstants.McpScopeWrite])).Token;
            }

            return new Host { Factory = factory, Client = factory.CreateClient(), Pat = pat, ProjectId = projectId };
        }

        public async ValueTask DisposeAsync() => await Factory.DisposeAsync();
    }
}
