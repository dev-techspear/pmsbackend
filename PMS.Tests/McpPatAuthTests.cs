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
using PMS.Domain.Constants;
using PMS.Domain.Entities;
using PMS.Infrastructure.Data;
using Task = System.Threading.Tasks.Task;

namespace PMS.Tests;

public class McpPatAuthTests
{
    [Fact]
    public async Task Pat_user_sees_the_same_projects_as_the_web_session_and_read_only_cannot_write()
    {
        await using var host = await Host.CreateAsync();
        var client = host.Factory.CreateClient();

        async Task<string[]> ProjectIds(string bearer)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/projects");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            var res = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            var data = doc.RootElement.GetProperty("data");
            if (data.ValueKind == JsonValueKind.Array)
                return data.EnumerateArray().Select(p => p.GetProperty("id").GetRawText()).OrderBy(x => x).ToArray();
            if (data.TryGetProperty("items", out var items))
                return items.EnumerateArray().Select(p => p.GetProperty("id").GetRawText()).OrderBy(x => x).ToArray();
            return [];
        }

        var jwtIds = await ProjectIds(host.Jwt);
        var patIds = await ProjectIds(host.WritePat);
        Assert.Equal(jwtIds, patIds);

        using (var write = new HttpRequestMessage(HttpMethod.Post, "/api/v1/mcp/tokens"))
        {
            write.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.ReadPat);
            write.Content = JsonContent.Create(new { name = "nested", scopes = new[] { "read" } });
            var res = await client.SendAsync(write);
            Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
            var body = await res.Content.ReadAsStringAsync();
            Assert.Contains(AppConstants.McpTokenReadOnlyMessage, body, StringComparison.Ordinal);
        }

        using (var writeOk = new HttpRequestMessage(HttpMethod.Post, "/api/v1/mcp/tokens"))
        {
            writeOk.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.WritePat);
            writeOk.Content = JsonContent.Create(new { name = "nested-ok", scopes = new[] { "read" } });
            Assert.Equal(HttpStatusCode.Created, (await client.SendAsync(writeOk)).StatusCode);
        }
    }

    [Fact]
    public async Task Two_pats_do_not_see_each_others_tokens()
    {
        await using var host = await Host.CreateAsync();
        var client = host.Factory.CreateClient();

        using var alphaList = new HttpRequestMessage(HttpMethod.Get, "/api/v1/mcp/tokens");
        alphaList.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.WritePat);
        using var alphaDoc = JsonDocument.Parse(await (await client.SendAsync(alphaList)).Content.ReadAsStringAsync());
        var alphaIds = alphaDoc.RootElement.GetProperty("data").EnumerateArray().Select(i => i.GetProperty("id").GetInt32()).ToArray();

        using var betaList = new HttpRequestMessage(HttpMethod.Get, "/api/v1/mcp/tokens");
        betaList.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.BetaWritePat);
        using var betaDoc = JsonDocument.Parse(await (await client.SendAsync(betaList)).Content.ReadAsStringAsync());
        var betaIds = betaDoc.RootElement.GetProperty("data").EnumerateArray().Select(i => i.GetProperty("id").GetInt32()).ToArray();

        Assert.DoesNotContain(host.AlphaTokenId, betaIds);
        Assert.DoesNotContain(host.BetaTokenId, alphaIds);
    }

    private sealed class Host : IAsyncDisposable
    {
        public required WebApplicationFactory<Program> Factory { get; init; }
        public required string Jwt { get; init; }
        public required string WritePat { get; init; }
        public required string ReadPat { get; init; }
        public required string BetaWritePat { get; init; }
        public required int AlphaTokenId { get; init; }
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

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var jwtService = scope.ServiceProvider.GetRequiredService<ITokenService>();
            var pats = scope.ServiceProvider.GetRequiredService<PMS.Application.Services.Interfaces.IPersonalAccessTokenService>();
            var active = await db.UserStatuses.FirstAsync(s => s.Name == "Active");
            var role = new Role
            {
                Name = "PatAuth",
                Description = "x",
                Permissions = "{\"mcp-use\":true,\"proj-view\":\"All\",\"proj-create\":true}",
            };
            db.Roles.Add(role);
            await db.SaveChangesAsync();

            var alpha = TestSupport.NewUser("alpha@patauth.test", role.Id, active.Id, false);
            var beta = TestSupport.NewUser("beta@patauth.test", role.Id, active.Id, false);
            db.Users.AddRange(alpha, beta);
            await db.SaveChangesAsync();

            var jwt = jwtService.GenerateAccessToken(alpha);
            var write = await pats.CreateAsync(alpha.Id, "write", [AppConstants.McpScopeRead, AppConstants.McpScopeWrite]);
            var read = await pats.CreateAsync(alpha.Id, "read", [AppConstants.McpScopeRead]);
            var betaWrite = await pats.CreateAsync(beta.Id, "beta-write", [AppConstants.McpScopeRead, AppConstants.McpScopeWrite]);

            return new Host
            {
                Factory = factory,
                Jwt = jwt,
                WritePat = write.Token,
                ReadPat = read.Token,
                BetaWritePat = betaWrite.Token,
                AlphaTokenId = write.Id,
                BetaTokenId = betaWrite.Id,
            };
        }

        public async ValueTask DisposeAsync() => await Factory.DisposeAsync();
    }
}
