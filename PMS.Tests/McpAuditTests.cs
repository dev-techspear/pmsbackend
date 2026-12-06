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

public class McpAuditTests
{
    [Fact]
    public void Redaction_strips_token_and_secret_keys()
    {
        var svc = new PMS.Application.Services.Implementations.McpAuditService(
            Microsoft.Extensions.Logging.Abstractions.NullLogger<PMS.Application.Services.Implementations.McpAuditService>.Instance,
            null!);
        var redacted = svc.RedactArguments("""{"token":"pms_pat_secret","task_name":"ok","password":"x"}""");
        Assert.Contains(AppConstants.McpRedactedPlaceholder, redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("pms_pat_secret", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("\"x\"", redacted, StringComparison.Ordinal);
        Assert.Contains("ok", redacted, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Tools_call_writes_redacted_audit_row()
    {
        await using var host = await Host.CreateAsync();
        using var call = Rpc(host.Pat,
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"" + AppConstants.McpToolPing
            + "\",\"arguments\":{\"token\":\"pms_pat_should_not_persist\",\"note\":\"hi\"}}}");
        var res = await host.Client.SendAsync(call);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        using var scope = host.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var row = await db.McpAuditLogs.OrderByDescending(a => a.Id).FirstAsync();
        Assert.Equal(AppConstants.McpToolPing, row.ToolName);
        Assert.Equal(host.TokenId, row.TokenId);
        Assert.DoesNotContain("pms_pat_should_not_persist", row.ArgumentsRedacted ?? "", StringComparison.Ordinal);
        Assert.Contains(AppConstants.McpRedactedPlaceholder, row.ArgumentsRedacted ?? "", StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refused_call_is_audited_as_denied_not_ok()
    {
        await using var host = await Host.CreateAsync();
        // The audit role holds no user-view, so the filter refuses `users` (the HTTP status is still 200).
        using var call = Rpc(host.Pat,
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"" + AppConstants.McpToolUsers + "\",\"arguments\":{}}}");
        var res = await host.Client.SendAsync(call);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        using var scope = host.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var row = await db.McpAuditLogs.OrderByDescending(a => a.Id).FirstAsync();
        Assert.Equal(AppConstants.McpToolUsers, row.ToolName);
        Assert.Equal(AppConstants.McpAuditOutcomeDenied, row.Outcome);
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

    private sealed class Host : IAsyncDisposable
    {
        public required WebApplicationFactory<Program> Factory { get; init; }
        public required HttpClient Client { get; init; }
        public required string Pat { get; init; }
        public required int TokenId { get; init; }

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
            int tokenId;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var pats = scope.ServiceProvider.GetRequiredService<IPersonalAccessTokenService>();
                var active = await db.UserStatuses.FirstAsync(s => s.Name == "Active");
                var role = new Role
                {
                    Name = "McpAuditRole",
                    Description = "x",
                    Permissions = "{\"mcp-use\":true,\"audit-view\":\"All\",\"proj-view\":\"All\",\"task-view\":\"All\"}",
                };
                db.Roles.Add(role);
                await db.SaveChangesAsync();
                var user = TestSupport.NewUser("audit@mcp.test", role.Id, active.Id, false);
                db.Users.Add(user);
                await db.SaveChangesAsync();
                var created = await pats.CreateAsync(user.Id, "a", [AppConstants.McpScopeRead, AppConstants.McpScopeWrite]);
                pat = created.Token;
                tokenId = created.Id;
            }

            return new Host { Factory = factory, Client = factory.CreateClient(), Pat = pat, TokenId = tokenId };
        }

        public async ValueTask DisposeAsync() => await Factory.DisposeAsync();
    }
}
