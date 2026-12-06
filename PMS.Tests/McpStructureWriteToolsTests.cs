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
using Task = System.Threading.Tasks.Task;

namespace PMS.Tests;

public class McpStructureWriteToolsTests
{
    [Fact]
    public async Task Viewer_without_milestone_create_is_refused()
    {
        await using var host = await Host.CreateAsync();
        using var req = Rpc(host.ViewerPat,
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"" + AppConstants.McpToolCreateMilestone
            + "\",\"arguments\":{\"milestone_name\":\"Nope\",\"project_id\":" + host.ProjectId + "}}}");
        var body = ExtractJson(await (await host.Client.SendAsync(req)).Content.ReadAsStringAsync());
        Assert.Contains(AppConstants.McpPermissionDeniedMessage, body, StringComparison.Ordinal);
        using var scope = host.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.Milestones.AnyAsync(m => m.MilestoneName == "Nope"));
    }

    [Fact]
    public async Task Writer_can_create_milestone_and_task_list()
    {
        await using var host = await Host.CreateAsync();
        using var msReq = Rpc(host.Pat,
            "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"" + AppConstants.McpToolCreateMilestone
            + "\",\"arguments\":{\"milestone_name\":\"Ship\",\"project_id\":" + host.ProjectId + "}}}");
        var msBody = ExtractJson(await (await host.Client.SendAsync(msReq)).Content.ReadAsStringAsync());
        Assert.Contains("Ship", msBody, StringComparison.Ordinal);

        using var tlReq = Rpc(host.Pat,
            "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"" + AppConstants.McpToolCreateTaskList
            + "\",\"arguments\":{\"name\":\"Sprint\",\"project_id\":" + host.ProjectId + "}}}");
        var tlBody = ExtractJson(await (await host.Client.SendAsync(tlReq)).Content.ReadAsStringAsync());
        Assert.Contains("Sprint", tlBody, StringComparison.Ordinal);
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
        public required string ViewerPat { get; init; }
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
            string viewerPat;
            int projectId;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var pats = scope.ServiceProvider.GetRequiredService<IPersonalAccessTokenService>();
                var active = await db.UserStatuses.FirstAsync(s => s.Name == "Active");
                var writer = new Role
                {
                    Name = "McpStructWriter",
                    Description = "x",
                    Permissions = "{\"mcp-use\":true,\"proj-view\":\"All\",\"task-view\":\"All\",\"task-create\":true,\"task-edit\":\"All\",\"tasklist-create\":true,\"tasklist-edit\":\"All\",\"milestone-view\":\"All\",\"milestone-create\":true,\"milestone-edit\":\"All\"}",
                };
                var viewer = new Role
                {
                    Name = "McpStructViewer",
                    Description = "x",
                    Permissions = "{\"mcp-use\":true,\"proj-view\":\"All\",\"task-view\":\"All\",\"milestone-view\":\"All\",\"milestone-create\":false,\"milestone-edit\":\"None\"}",
                };
                db.Roles.AddRange(writer, viewer);
                await db.SaveChangesAsync();
                var alpha = TestSupport.NewUser("struct@mcp.test", writer.Id, active.Id, false);
                var viewUser = TestSupport.NewUser("structview@mcp.test", viewer.Id, active.Id, false);
                db.Users.AddRange(alpha, viewUser);
                await db.SaveChangesAsync();
                var project = TestSupport.NewProject("Struct Proj", alpha.Id);
                project.PublicId = "PRJ-STRUCT1";
                db.Projects.Add(project);
                await db.SaveChangesAsync();
                projectId = project.Id;
                pat = (await pats.CreateAsync(alpha.Id, "w", [AppConstants.McpScopeRead, AppConstants.McpScopeWrite])).Token;
                viewerPat = (await pats.CreateAsync(viewUser.Id, "v", [AppConstants.McpScopeRead, AppConstants.McpScopeWrite])).Token;
            }

            return new Host
            {
                Factory = factory,
                Client = factory.CreateClient(),
                Pat = pat,
                ViewerPat = viewerPat,
                ProjectId = projectId,
            };
        }

        public async ValueTask DisposeAsync() => await Factory.DisposeAsync();
    }
}
