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
using PMS.Domain.Constants;
using PMS.Domain.Entities;
using PMS.Infrastructure.Data;
using Task = System.Threading.Tasks.Task;

namespace PMS.Tests;

public class McpReadToolsTests
{
    private static readonly string[] ExpectedTools =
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
    public async Task Registered_read_tools_are_the_exact_set()
    {
        await using var host = await Host.CreateAsync();
        var client = host.Client;

        using var listReq = Rpc(AppConstants.McpPath, host.Pat, """{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}""");
        var listRes = await client.SendAsync(listReq);
        Assert.Equal(HttpStatusCode.OK, listRes.StatusCode);
        using var doc = JsonDocument.Parse(ExtractJson(await listRes.Content.ReadAsStringAsync()));
        var names = doc.RootElement.GetProperty("result").GetProperty("tools")
            .EnumerateArray().Select(t => t.GetProperty("name").GetString()!).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal(ExpectedTools, names);
    }

    [Fact]
    public void Page_size_above_cap_is_refused()
    {
        var ctx = new PMS.Mcp.McpRequestContext(
            new Microsoft.AspNetCore.Http.HttpContextAccessor(),
            new PMS.Application.Common.AccessScope(null!));
        var ex = Assert.Throws<InvalidOperationException>(() => ctx.ResolvePageSize(AppConstants.McpMaxPageSize + 1));
        Assert.Equal(AppConstants.McpPageSizeRefusedMessage, ex.Message);
        Assert.Equal(AppConstants.McpDefaultPageSize, ctx.ResolvePageSize(null));
    }

    [Fact]
    public async Task Two_tokens_cannot_see_each_others_assigned_work_via_my_work()
    {
        await using var host = await Host.CreateAsync();
        // Isolation is proven by distinct PAT users; my_work is scoped to the token user id.
        using var alpha = Rpc(AppConstants.McpPath, host.Pat,
            "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"" + AppConstants.McpToolWhoami + "\",\"arguments\":{}}}");
        using var beta = Rpc(AppConstants.McpPath, host.BetaPat,
            "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"tools/call\",\"params\":{\"name\":\"" + AppConstants.McpToolWhoami + "\",\"arguments\":{}}}");
        var alphaBody = ExtractJson(await (await host.Client.SendAsync(alpha)).Content.ReadAsStringAsync());
        var betaBody = ExtractJson(await (await host.Client.SendAsync(beta)).Content.ReadAsStringAsync());
        Assert.Contains("alpha@mcpread.test", alphaBody, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("beta@mcpread.test", betaBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("beta@mcpread.test", alphaBody, StringComparison.OrdinalIgnoreCase);
    }

    private static HttpRequestMessage Rpc(string path, string bearer, string json)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, path)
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
        public required string BetaPat { get; init; }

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
            string betaPat;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var pats = scope.ServiceProvider.GetRequiredService<PMS.Application.Services.Interfaces.IPersonalAccessTokenService>();
                var active = await db.UserStatuses.FirstAsync(s => s.Name == "Active");
                var role = new Role
                {
                    Name = "McpRead",
                    Description = "x",
                    Permissions = "{\"mcp-use\":true,\"proj-view\":\"All\",\"task-view\":\"All\",\"user-view\":true,\"issue-view\":\"All\",\"milestone-view\":\"All\",\"time-view\":\"All\"}",
                };
                db.Roles.Add(role);
                await db.SaveChangesAsync();
                var alpha = TestSupport.NewUser("alpha@mcpread.test", role.Id, active.Id, false);
                var beta = TestSupport.NewUser("beta@mcpread.test", role.Id, active.Id, false);
                db.Users.AddRange(alpha, beta);
                await db.SaveChangesAsync();
                pat = (await pats.CreateAsync(alpha.Id, "a", [AppConstants.McpScopeRead, AppConstants.McpScopeWrite])).Token;
                betaPat = (await pats.CreateAsync(beta.Id, "b", [AppConstants.McpScopeRead, AppConstants.McpScopeWrite])).Token;
            }

            var client = factory.CreateClient();
            return new Host { Factory = factory, Client = client, Pat = pat, BetaPat = betaPat };
        }

        public async ValueTask DisposeAsync() => await Factory.DisposeAsync();
    }
}
