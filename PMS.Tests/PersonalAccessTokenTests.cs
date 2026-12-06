using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PMS.Application.Common.Interfaces;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;
using PMS.Domain.Entities;
using PMS.Infrastructure.Data;
using Task = System.Threading.Tasks.Task;

namespace PMS.Tests;

public class PersonalAccessTokenTests
{
    [Fact]
    public async Task Create_shows_plaintext_once_list_never_returns_it_and_revoke_stops_lookup()
    {
        await using var host = await Host.CreateAsync();
        var client = host.Factory.CreateClient();

        using (var create = new HttpRequestMessage(HttpMethod.Post, "/api/v1/mcp/tokens"))
        {
            create.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.AlphaJwt);
            create.Content = JsonContent.Create(new { name = "ide", scopes = new[] { "read", "write" } });
            var created = await client.SendAsync(create);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            using var doc = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
            var data = doc.RootElement.GetProperty("data");
            var plaintext = data.GetProperty("token").GetString();
            Assert.StartsWith(AppConstants.McpTokenPrefix, plaintext);
            Assert.Equal(AppConstants.McpTokenVisiblePrefixLength, data.GetProperty("prefix").GetString()!.Length);
            host.Plaintext = plaintext!;
            host.TokenId = data.GetProperty("id").GetInt32();
        }

        using (var list = new HttpRequestMessage(HttpMethod.Get, "/api/v1/mcp/tokens"))
        {
            list.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.AlphaJwt);
            var listed = await client.SendAsync(list);
            Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
            var body = await listed.Content.ReadAsStringAsync();
            Assert.DoesNotContain(host.Plaintext, body, StringComparison.Ordinal);
            Assert.DoesNotContain("tokenHash", body, StringComparison.OrdinalIgnoreCase);
            using var doc = JsonDocument.Parse(body);
            var items = doc.RootElement.GetProperty("data").EnumerateArray().ToArray();
            Assert.Contains(items, i => i.GetProperty("id").GetInt32() == host.TokenId);
        }

        using (var scope = host.Factory.Services.CreateScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<IPersonalAccessTokenService>();
            Assert.NotNull(await svc.FindActiveByPlaintextAsync(host.Plaintext));
        }

        using (var revoke = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/mcp/tokens/{host.TokenId}/revoke"))
        {
            revoke.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.AlphaJwt);
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(revoke)).StatusCode);
        }

        using (var scope = host.Factory.Services.CreateScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<IPersonalAccessTokenService>();
            Assert.Null(await svc.FindActiveByPlaintextAsync(host.Plaintext));
        }
    }

    [Fact]
    public async Task Two_users_cannot_see_or_revoke_each_others_tokens_and_limit_is_enforced()
    {
        await using var host = await Host.CreateAsync();
        var client = host.Factory.CreateClient();

        async Task<int> Create(string jwt, string name)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/mcp/tokens");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
            req.Content = JsonContent.Create(new { name, scopes = new[] { "read" } });
            var res = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.Created, res.StatusCode);
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            return doc.RootElement.GetProperty("data").GetProperty("id").GetInt32();
        }

        var alphaId = await Create(host.AlphaJwt, "a1");
        var betaId = await Create(host.BetaJwt, "b1");

        using (var list = new HttpRequestMessage(HttpMethod.Get, "/api/v1/mcp/tokens"))
        {
            list.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.AlphaJwt);
            using var doc = JsonDocument.Parse(await (await client.SendAsync(list)).Content.ReadAsStringAsync());
            var ids = doc.RootElement.GetProperty("data").EnumerateArray().Select(i => i.GetProperty("id").GetInt32()).ToArray();
            Assert.Contains(alphaId, ids);
            Assert.DoesNotContain(betaId, ids);
        }

        using (var revoke = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/mcp/tokens/{betaId}/revoke"))
        {
            revoke.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.AlphaJwt);
            Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(revoke)).StatusCode);
        }

        for (var i = 0; i < AppConstants.McpTokensPerUserLimit - 1; i++)
            await Create(host.AlphaJwt, "extra-" + i);

        using (var over = new HttpRequestMessage(HttpMethod.Post, "/api/v1/mcp/tokens"))
        {
            over.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.AlphaJwt);
            over.Content = JsonContent.Create(new { name = "overflow", scopes = new[] { "read" } });
            var res = await client.SendAsync(over);
            Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
            var body = await res.Content.ReadAsStringAsync();
            Assert.Contains(AppConstants.McpTokenLimitMessage, body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Delete_scope_is_refused()
    {
        await using var host = await Host.CreateAsync();
        var client = host.Factory.CreateClient();
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/mcp/tokens");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.AlphaJwt);
        req.Content = JsonContent.Create(new { name = "bad", scopes = new[] { "read", "delete" } });
        var res = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task Expires_in_days_allowlist_is_enforced_and_applied()
    {
        await using var host = await Host.CreateAsync();
        var client = host.Factory.CreateClient();

        using (var bad = new HttpRequestMessage(HttpMethod.Post, "/api/v1/mcp/tokens"))
        {
            bad.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.AlphaJwt);
            bad.Content = JsonContent.Create(new { name = "bad-life", scopes = new[] { "read" }, expires_in_days = 7 });
            var res = await client.SendAsync(bad);
            Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
            Assert.Contains(AppConstants.McpTokenLifetimeInvalidMessage, await res.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        foreach (var days in AppConstants.McpTokenLifetimeOptionsDays)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/mcp/tokens");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.AlphaJwt);
            req.Content = JsonContent.Create(new { name = "life-" + days, scopes = new[] { "read" }, expires_in_days = days });
            var res = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.Created, res.StatusCode);
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            var data = doc.RootElement.GetProperty("data");
            var created = data.GetProperty("created_at").GetDateTime();
            var expires = data.GetProperty("expires_at").GetDateTime();
            Assert.Equal(days, (int)Math.Round((expires - created).TotalDays));
        }
    }

    [Fact]
    public async Task Create_without_scopes_defaults_to_read_only_never_write()
    {
        await using var host = await Host.CreateAsync();
        var client = host.Factory.CreateClient();

        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/mcp/tokens");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.AlphaJwt);
        req.Content = JsonContent.Create(new { name = "no-scopes" });
        var res = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        var scopes = doc.RootElement.GetProperty("data").GetProperty("scopes")
            .EnumerateArray().Select(x => x.GetString()).ToArray();
        Assert.Equal(new[] { AppConstants.McpScopeRead }, scopes);
    }

    private sealed class Host : IAsyncDisposable
    {
        public required WebApplicationFactory<Program> Factory { get; init; }
        public required string AlphaJwt { get; init; }
        public required string BetaJwt { get; init; }
        public string Plaintext { get; set; } = "";
        public int TokenId { get; set; }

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

            string alphaJwt;
            string betaJwt;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var tokens = scope.ServiceProvider.GetRequiredService<ITokenService>();
                var active = await db.UserStatuses.FirstAsync(s => s.Name == "Active");
                var role = new Role { Name = "McpUser", Description = "x", Permissions = "{\"mcp-use\":true}" };
                db.Roles.Add(role);
                await db.SaveChangesAsync();
                var alpha = TestSupport.NewUser("alpha@pat.test", role.Id, active.Id, false);
                var beta = TestSupport.NewUser("beta@pat.test", role.Id, active.Id, false);
                db.Users.AddRange(alpha, beta);
                await db.SaveChangesAsync();
                alphaJwt = tokens.GenerateAccessToken(alpha);
                betaJwt = tokens.GenerateAccessToken(beta);
            }

            return new Host { Factory = factory, AlphaJwt = alphaJwt, BetaJwt = betaJwt };
        }

        public async ValueTask DisposeAsync() => await Factory.DisposeAsync();
    }
}
