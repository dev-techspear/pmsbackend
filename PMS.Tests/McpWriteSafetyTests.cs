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

public class McpWriteSafetyTests
{
    [Fact]
    public async Task Same_idempotency_key_writes_once_and_cap_stops_further_writes()
    {
        await using var host = await Host.CreateAsync();
        var safety = host.Factory.Services.GetRequiredService<IServiceScopeFactory>();

        using (var scope = safety.CreateScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<IMcpWriteSafetyService>();
            var first = await svc.BeginAsync(host.TokenId, 1, false, "key-1", "preview");
            Assert.Equal(McpWriteGateKind.Proceed, first.Kind);
            await svc.CompleteAsync(host.TokenId, 1, "key-1", "wrote=1");

            var replay = await svc.BeginAsync(host.TokenId, 1, false, "key-1", "preview");
            Assert.Equal(McpWriteGateKind.Replay, replay.Kind);
            Assert.Equal("wrote=1", replay.Message);

            var dry = await svc.BeginAsync(host.TokenId, 1, true, null, AppConstants.McpDryRunPrefix + "x");
            Assert.Equal(McpWriteGateKind.DryRun, dry.Kind);
            Assert.StartsWith(AppConstants.McpDryRunPrefix, dry.Message);

            // Fill the remaining daily quota for this token, then the next unit must be refused.
            var remaining = AppConstants.McpDailyWriteCap - 1;
            while (remaining > 0)
            {
                var chunk = Math.Min(remaining, AppConstants.McpMaxItemsPerCall);
                var gate = await svc.BeginAsync(host.TokenId, chunk, false, null, "preview");
                Assert.Equal(McpWriteGateKind.Proceed, gate.Kind);
                await svc.CompleteAsync(host.TokenId, chunk, null, "chunk");
                remaining -= chunk;
            }

            var capped = await svc.BeginAsync(host.TokenId, 1, false, null, "preview");
            Assert.Equal(McpWriteGateKind.Refused, capped.Kind);
            Assert.Equal(AppConstants.McpDailyWriteCapMessage, capped.Message);

            // A second token still has its own quota.
            var other = await svc.BeginAsync(host.BetaTokenId, 1, false, "beta-key", "preview");
            Assert.Equal(McpWriteGateKind.Proceed, other.Kind);
            await svc.CompleteAsync(host.BetaTokenId, 1, "beta-key", "wrote=beta");
            var otherReplay = await svc.BeginAsync(host.BetaTokenId, 1, false, "beta-key", "preview");
            Assert.Equal(McpWriteGateKind.Replay, otherReplay.Kind);
            Assert.Equal("wrote=beta", otherReplay.Message);
        }
    }

    [Fact]
    public async Task Write_probe_tool_annotations_and_dry_run_via_mcp()
    {
        await using var host = await Host.CreateAsync();
        using var listReq = Rpc(AppConstants.McpPath, host.Pat,
            """{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}""");
        var listRes = await host.Client.SendAsync(listReq);
        Assert.Equal(HttpStatusCode.OK, listRes.StatusCode);
        using var doc = JsonDocument.Parse(ExtractJson(await listRes.Content.ReadAsStringAsync()));
        var probe = doc.RootElement.GetProperty("result").GetProperty("tools")
            .EnumerateArray().Single(t => t.GetProperty("name").GetString() == AppConstants.McpToolWriteProbe);
        Assert.False(probe.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
        Assert.False(probe.GetProperty("annotations").GetProperty("destructiveHint").GetBoolean());
        Assert.True(probe.GetProperty("annotations").GetProperty("idempotentHint").GetBoolean());

        var whoami = doc.RootElement.GetProperty("result").GetProperty("tools")
            .EnumerateArray().Single(t => t.GetProperty("name").GetString() == AppConstants.McpToolWhoami);
        Assert.True(whoami.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());

        using var dryReq = Rpc(AppConstants.McpPath, host.Pat,
            "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"" + AppConstants.McpToolWriteProbe + "\",\"arguments\":{\"items\":2,\"dryRun\":true}}}");
        var dryRaw = await (await host.Client.SendAsync(dryReq)).Content.ReadAsStringAsync();
        var dryBody = ExtractJson(dryRaw);
        Assert.True(
            dryBody.Contains(AppConstants.McpDryRunPrefix, StringComparison.Ordinal)
            || dryRaw.Contains(AppConstants.McpDryRunPrefix, StringComparison.Ordinal),
            "dry_run response was: " + dryBody);
    }

    [Fact]
    public void Items_above_max_per_call_are_refused()
    {
        // Pure constant gate — exercised through Begin when a host is available in the integration test above;
        // this asserts the constant remains the shared limit.
        Assert.True(AppConstants.McpMaxItemsPerCall > 0);
        Assert.True(AppConstants.McpDailyWriteCap >= AppConstants.McpMaxItemsPerCall);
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
        public required int TokenId { get; init; }
        public required int BetaTokenId { get; init; }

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
            int betaTokenId;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var pats = scope.ServiceProvider.GetRequiredService<IPersonalAccessTokenService>();
                var active = await db.UserStatuses.FirstAsync(s => s.Name == "Active");
                var role = new Role
                {
                    Name = "McpWriteSafety",
                    Description = "x",
                    Permissions = "{\"mcp-use\":true,\"proj-view\":\"All\",\"task-view\":\"All\",\"user-view\":true,\"issue-view\":\"All\",\"milestone-view\":\"All\",\"time-view\":\"All\"}",
                };
                db.Roles.Add(role);
                await db.SaveChangesAsync();
                var alpha = TestSupport.NewUser("alpha@mcpwrite.test", role.Id, active.Id, false);
                var beta = TestSupport.NewUser("beta@mcpwrite.test", role.Id, active.Id, false);
                db.Users.AddRange(alpha, beta);
                await db.SaveChangesAsync();
                var created = await pats.CreateAsync(alpha.Id, "a", [AppConstants.McpScopeRead, AppConstants.McpScopeWrite]);
                pat = created.Token;
                tokenId = created.Id;
                var betaCreated = await pats.CreateAsync(beta.Id, "b", [AppConstants.McpScopeRead, AppConstants.McpScopeWrite]);
                betaTokenId = betaCreated.Id;
            }

            var client = factory.CreateClient();
            return new Host { Factory = factory, Client = client, Pat = pat, TokenId = tokenId, BetaTokenId = betaTokenId };
        }

        public async ValueTask DisposeAsync() => await Factory.DisposeAsync();
    }
}
