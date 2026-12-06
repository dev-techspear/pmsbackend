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
using Task = System.Threading.Tasks.Task;

namespace PMS.Tests;

/// <summary>
/// SC008 contract / permission / lifecycle suite. Hosted tests use the Testing environment
/// (in-memory). Schema and migration proofs use UseSqlServer against the real EF model so CI
/// with SQL Server can run the relational path the same way as production.
/// </summary>
public class McpContractTests
{
    [Fact]
    public async Task Tools_list_contract_includes_ping_and_create_task()
    {
        await using var host = await Host.CreateAsync();
        using var req = Rpc(host.WriterPat, """{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}""");
        var res = await host.Client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        using var doc = JsonDocument.Parse(ExtractJson(await res.Content.ReadAsStringAsync()));
        var names = doc.RootElement.GetProperty("result").GetProperty("tools")
            .EnumerateArray().Select(t => t.GetProperty("name").GetString()!).ToHashSet(StringComparer.Ordinal);
        Assert.Contains(AppConstants.McpToolPing, names);
        Assert.Contains(AppConstants.McpToolWhoami, names);
        Assert.Contains(AppConstants.McpToolCreateTask, names);
        Assert.Contains(AppConstants.McpToolCreateMilestone, names);
        Assert.DoesNotContain(names, n => n.Contains("delete", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Viewer_cannot_write_and_cross_user_whoami_is_isolated()
    {
        await using var host = await Host.CreateAsync();
        using var write = Rpc(host.ViewerPat,
            "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"" + AppConstants.McpToolCreateTask
            + "\",\"arguments\":{\"task_name\":\"Denied\",\"project_id\":" + host.ProjectId + "}}}");
        var writeBody = ExtractJson(await (await host.Client.SendAsync(write)).Content.ReadAsStringAsync());
        Assert.Contains(AppConstants.McpPermissionDeniedMessage, writeBody, StringComparison.Ordinal);

        using var a = Rpc(host.WriterPat,
            "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"" + AppConstants.McpToolWhoami + "\",\"arguments\":{}}}");
        using var b = Rpc(host.ViewerPat,
            "{\"jsonrpc\":\"2.0\",\"id\":4,\"method\":\"tools/call\",\"params\":{\"name\":\"" + AppConstants.McpToolWhoami + "\",\"arguments\":{}}}");
        var aBody = ExtractJson(await (await host.Client.SendAsync(a)).Content.ReadAsStringAsync());
        var bBody = ExtractJson(await (await host.Client.SendAsync(b)).Content.ReadAsStringAsync());
        Assert.Contains("writer@mcpcontract.test", aBody, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("viewer@mcpcontract.test", bBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("viewer@mcpcontract.test", aBody, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Revoked_token_is_rejected_immediately()
    {
        await using var host = await Host.CreateAsync();
        using (var scope = host.Factory.Services.CreateScope())
        {
            var pats = scope.ServiceProvider.GetRequiredService<IPersonalAccessTokenService>();
            Assert.True(await pats.RevokeAsync(host.WriterUserId, host.WriterTokenId));
        }

        using var req = Rpc(host.WriterPat,
            "{\"jsonrpc\":\"2.0\",\"id\":5,\"method\":\"tools/call\",\"params\":{\"name\":\"" + AppConstants.McpToolPing + "\",\"arguments\":{}}}");
        var res = await host.Client.SendAsync(req);
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public void SqlServer_model_exposes_mcp_tables_for_ci()
    {
        using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlServer("Server=localhost;Database=never_connected;Trusted_Connection=True;")
            .Options);
        Assert.NotNull(db.Model.FindEntityType(typeof(PersonalAccessToken)));
        Assert.NotNull(db.Model.FindEntityType(typeof(McpAuditLog)));
        Assert.NotNull(db.Model.FindEntityType(typeof(McpUsageDaily)));
        Assert.NotNull(db.Model.FindEntityType(typeof(McpIdempotencyKey)));
        Assert.Equal(AppConstants.PmsSchema, db.Model.FindEntityType(typeof(PersonalAccessToken))!.GetSchema());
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
        public required string WriterPat { get; init; }
        public required string ViewerPat { get; init; }
        public required int WriterUserId { get; init; }
        public required int WriterTokenId { get; init; }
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

            string writerPat;
            string viewerPat;
            int writerUserId;
            int writerTokenId;
            int projectId;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var pats = scope.ServiceProvider.GetRequiredService<IPersonalAccessTokenService>();
                var active = await db.UserStatuses.FirstAsync(s => s.Name == "Active");
                var writer = new Role
                {
                    Name = "McpContractWriter",
                    Description = "x",
                    Permissions = "{\"mcp-use\":true,\"proj-view\":\"All\",\"task-view\":\"All\",\"task-create\":true,\"task-edit\":\"All\",\"milestone-create\":true,\"milestone-edit\":\"All\",\"tasklist-create\":true}",
                };
                var viewer = new Role
                {
                    Name = "McpContractViewer",
                    Description = "x",
                    Permissions = "{\"mcp-use\":true,\"proj-view\":\"All\",\"task-view\":\"All\",\"task-create\":false,\"task-edit\":\"None\"}",
                };
                db.Roles.AddRange(writer, viewer);
                await db.SaveChangesAsync();
                var wUser = TestSupport.NewUser("writer@mcpcontract.test", writer.Id, active.Id, false);
                var vUser = TestSupport.NewUser("viewer@mcpcontract.test", viewer.Id, active.Id, false);
                db.Users.AddRange(wUser, vUser);
                await db.SaveChangesAsync();
                var project = TestSupport.NewProject("Contract Proj", wUser.Id);
                project.PublicId = "PRJ-CONTRACT1";
                db.Projects.Add(project);
                await db.SaveChangesAsync();
                projectId = project.Id;
                writerUserId = wUser.Id;
                var created = await pats.CreateAsync(wUser.Id, "w", [AppConstants.McpScopeRead, AppConstants.McpScopeWrite]);
                writerPat = created.Token;
                writerTokenId = created.Id;
                viewerPat = (await pats.CreateAsync(vUser.Id, "v", [AppConstants.McpScopeRead, AppConstants.McpScopeWrite])).Token;
            }

            return new Host
            {
                Factory = factory,
                Client = factory.CreateClient(),
                WriterPat = writerPat,
                ViewerPat = viewerPat,
                WriterUserId = writerUserId,
                WriterTokenId = writerTokenId,
                ProjectId = projectId,
            };
        }

        public async ValueTask DisposeAsync() => await Factory.DisposeAsync();
    }
}
