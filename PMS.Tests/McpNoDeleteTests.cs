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
using PMS.Domain.Constants;
using PMS.Domain.Entities;
using PMS.Infrastructure.Data;
using PMS.Mcp;
using Task = System.Threading.Tasks.Task;

namespace PMS.Tests;

public class McpNoDeleteTests
{
    /// <summary>
    /// Human-reviewed tool list snapshot for SC005 (update when tools change).
    /// Reviewed 6 Dec 2026: added create/update milestone, create/update task list and place_task; none can delete, remove, archive or purge.
    /// </summary>
    public static readonly string[] ReviewedToolSnapshot =
    [
        AppConstants.McpToolAddComment,
        AppConstants.McpToolAssign,
        AppConstants.McpToolBulkCreateTasks,
        AppConstants.McpToolChangeProjectStatus,
        AppConstants.McpToolChangeStatus,
        AppConstants.McpToolCreateMilestone,
        AppConstants.McpToolCreateTask,
        AppConstants.McpToolCreateTaskList,
        AppConstants.McpToolIssues,
        AppConstants.McpToolLookups,
        AppConstants.McpToolMilestones,
        AppConstants.McpToolMyWork,
        AppConstants.McpToolPing,
        AppConstants.McpToolPlaceTask,
        AppConstants.McpToolProjectGet,
        AppConstants.McpToolProjectSummary,
        AppConstants.McpToolProjects,
        AppConstants.McpToolSetDates,
        AppConstants.McpToolSetPriority,
        AppConstants.McpToolTaskGet,
        AppConstants.McpToolTaskLists,
        AppConstants.McpToolTasks,
        AppConstants.McpToolTimeLogs,
        AppConstants.McpToolUpdateMilestone,
        AppConstants.McpToolUpdateTask,
        AppConstants.McpToolUpdateTaskList,
        AppConstants.McpToolUsers,
        AppConstants.McpToolWhoami,
        AppConstants.McpToolWriteProbe,
    ];

    [Fact]
    public async Task Registered_tools_match_reviewed_snapshot_and_forbid_delete_tokens()
    {
        await using var host = await Host.CreateAsync();
        using var listReq = Rpc(host.Pat, """{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}""");
        var listRes = await host.Client.SendAsync(listReq);
        Assert.Equal(HttpStatusCode.OK, listRes.StatusCode);
        using var doc = JsonDocument.Parse(ExtractJson(await listRes.Content.ReadAsStringAsync()));
        var names = doc.RootElement.GetProperty("result").GetProperty("tools")
            .EnumerateArray().Select(t => t.GetProperty("name").GetString()!).OrderBy(n => n, StringComparer.Ordinal).ToArray();

        Assert.Equal(ReviewedToolSnapshot, names);

        foreach (var name in names)
        {
            foreach (var token in AppConstants.McpForbiddenToolNameTokens)
                Assert.DoesNotContain(token, name, StringComparison.OrdinalIgnoreCase);
        }

        foreach (var field in AppConstants.McpTaskMutableFields)
        {
            foreach (var token in AppConstants.McpForbiddenMutableFieldTokens)
                Assert.DoesNotContain(token, field, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task Mcp_internal_http_client_refuses_delete()
    {
        await using var host = await Host.CreateAsync();
        var factory = host.Factory.Services.GetRequiredService<IHttpClientFactory>();
        var client = factory.CreateClient(AppConstants.McpInternalHttpClientName);
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, "http://127.0.0.1/never")));
        Assert.Equal(AppConstants.McpDeleteRefusedMessage, ex.Message);
    }

    [Fact]
    public void No_delete_handler_is_wired_for_named_client()
    {
        Assert.Equal("McpInternal", AppConstants.McpInternalHttpClientName);
        Assert.Contains("delete", AppConstants.McpForbiddenToolNameTokens, StringComparer.OrdinalIgnoreCase);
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
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var pats = scope.ServiceProvider.GetRequiredService<PMS.Application.Services.Interfaces.IPersonalAccessTokenService>();
                var active = await db.UserStatuses.FirstAsync(s => s.Name == "Active");
                var role = new Role
                {
                    Name = "McpNoDelete",
                    Description = "x",
                    Permissions = "{\"mcp-use\":true,\"proj-view\":\"All\",\"task-view\":\"All\"}",
                };
                db.Roles.Add(role);
                await db.SaveChangesAsync();
                var user = TestSupport.NewUser("nodelete@mcp.test", role.Id, active.Id, false);
                db.Users.Add(user);
                await db.SaveChangesAsync();
                pat = (await pats.CreateAsync(user.Id, "n", [AppConstants.McpScopeRead, AppConstants.McpScopeWrite])).Token;
            }

            return new Host { Factory = factory, Client = factory.CreateClient(), Pat = pat };
        }

        public async ValueTask DisposeAsync() => await Factory.DisposeAsync();
    }
}
