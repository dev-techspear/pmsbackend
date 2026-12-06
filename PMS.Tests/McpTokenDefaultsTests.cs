using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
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
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;
using PMS.Domain.Entities;
using PMS.Infrastructure.Data;
using Task = System.Threading.Tasks.Task;

namespace PMS.Tests;

/// <summary>BD042: safer token defaults for non-admin users, and the list of tools a role may call.</summary>
public class McpTokenDefaultsTests
{
    private const string Employee = "\"mcp-use\":true,\"proj-view\":\"All\",\"task-view\":\"All\",\"task-create\":true,\"task-edit\":\"All\"";
    private const string Manager = Employee + ",\"milestone-view\":\"All\",\"milestone-create\":true,\"milestone-edit\":\"All\",\"tasklist-create\":true,\"tasklist-edit\":\"All\",\"user-view\":\"All\",\"issue-view\":\"All\",\"time-view\":\"All\"";
    private const string Freelancer = "\"mcp-use\":true,\"task-view\":\"All\"";

    [Fact]
    public async Task Non_admin_write_token_is_capped_at_30_days_and_admin_is_not()
    {
        await using var host = await Host.CreateAsync();

        using (var res = await host.Create("employee", new { name = "w90", scopes = new[] { "write" }, expires_in_days = 90 }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
            Assert.Contains(AppConstants.McpNonAdminWriteLifetimeMessage, await res.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        // No lifetime given: a non-admin write token defaults to the cap, not the 90-day default.
        using (var res = await host.Create("employee", new { name = "w-default", scopes = new[] { "write" } }))
            Assert.Equal(AppConstants.McpNonAdminWriteMaxLifetimeDays, await Days(res));

        using (var res = await host.Create("employee", new { name = "w30", scopes = new[] { "write" }, expires_in_days = 30 }))
            Assert.Equal(30, await Days(res));

        // Read-only tokens keep every lifetime option, and no scope means read-only.
        using (var res = await host.Create("employee", new { name = "r365", scopes = new[] { "read" }, expires_in_days = 365 }))
            Assert.Equal(365, await Days(res));
        using (var res = await host.Create("employee", new { name = "none" }))
        {
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            Assert.Equal(new[] { AppConstants.McpScopeRead },
                doc.RootElement.GetProperty("data").GetProperty("scopes").EnumerateArray().Select(x => x.GetString()).ToArray());
        }

        // Admin behaviour is unchanged.
        using (var res = await host.Create("admin", new { name = "a365", scopes = new[] { "write" }, expires_in_days = 365 }))
            Assert.Equal(365, await Days(res));
        using (var res = await host.Create("admin", new { name = "a-default", scopes = new[] { "write" } }))
            Assert.Equal(AppConstants.McpTokenLifetimeDays, await Days(res));
    }

    [Theory]
    [InlineData("employee")]
    [InlineData("manager")]
    [InlineData("freelancer")]
    public async Task Tools_endpoint_lists_exactly_the_tools_the_mcp_lets_that_user_call(string who)
    {
        await using var host = await Host.CreateAsync();

        using var list = new HttpRequestMessage(HttpMethod.Get, "/api/v1/mcp/tools");
        list.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.Jwt[who]);
        using var listRes = await host.Client.SendAsync(list);
        Assert.Equal(HttpStatusCode.OK, listRes.StatusCode);
        using var doc = JsonDocument.Parse(await listRes.Content.ReadAsStringAsync());
        var listed = doc.RootElement.GetProperty("data").GetProperty("tools").EnumerateArray().Select(t => t.GetString()!).ToHashSet();

        // Ground truth: actually call every tool over /mcp and see which ones the permission check lets through.
        var callable = new HashSet<string>();
        foreach (var tool in AppConstants.McpToolPermissions.Keys.Where(k => k != AppConstants.McpToolWriteProbe))
        {
            using var call = new HttpRequestMessage(HttpMethod.Post, AppConstants.McpPath)
            {
                Content = new StringContent("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"" + tool + "\",\"arguments\":{}}}", Encoding.UTF8, "application/json"),
            };
            call.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.Pat[who]);
            call.Headers.Accept.ParseAdd("application/json");
            call.Headers.Accept.ParseAdd("text/event-stream");
            var body = await (await host.Client.SendAsync(call)).Content.ReadAsStringAsync();
            if (!body.Contains(AppConstants.McpPermissionDeniedMessage, StringComparison.Ordinal)) callable.Add(tool);
        }

        Assert.NotEmpty(callable);
        Assert.True(callable.SetEquals(listed),
            $"{who}: listed-only [{string.Join(",", listed.Except(callable))}] callable-only [{string.Join(",", callable.Except(listed))}]");
    }

    private static async Task<int> Days(HttpResponseMessage res)
    {
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        var data = doc.RootElement.GetProperty("data");
        return (int)Math.Round((data.GetProperty("expires_at").GetDateTime() - data.GetProperty("created_at").GetDateTime()).TotalDays);
    }

    private sealed class Host : IAsyncDisposable
    {
        public required WebApplicationFactory<Program> Factory { get; init; }
        public required HttpClient Client { get; init; }
        public required Dictionary<string, string> Jwt { get; init; }
        public required Dictionary<string, string> Pat { get; init; }

        public async Task<HttpResponseMessage> Create(string who, object body)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/mcp/tokens") { Content = JsonContent.Create(body) };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Jwt[who]);
            return await Client.SendAsync(req);
        }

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

            var jwt = new Dictionary<string, string>();
            var pat = new Dictionary<string, string>();
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var tokens = scope.ServiceProvider.GetRequiredService<ITokenService>();
                var pats = scope.ServiceProvider.GetRequiredService<IPersonalAccessTokenService>();
                var active = await db.UserStatuses.FirstAsync(s => s.Name == "Active");
                var admin = await db.Roles.FirstAsync(r => r.Name == AppConstants.RoleAdmin);
                var employee = new Role { Name = "TdEmployee", Description = "x", Permissions = "{" + Employee + "}" };
                var manager = new Role { Name = "TdManager", Description = "x", Permissions = "{" + Manager + "}" };
                var freelancer = new Role { Name = "TdFreelancer", Description = "x", Permissions = "{" + Freelancer + "}" };
                db.Roles.AddRange(employee, manager, freelancer);
                await db.SaveChangesAsync();

                foreach (var (key, role, external) in new[]
                {
                    ("admin", admin, false), ("employee", employee, false), ("manager", manager, false), ("freelancer", freelancer, true),
                })
                {
                    var user = TestSupport.NewUser(key + "@tokens.test", role.Id, active.Id, external);
                    db.Users.Add(user);
                    await db.SaveChangesAsync();
                    jwt[key] = tokens.GenerateAccessToken(user);
                    pat[key] = (await pats.CreateAsync(user.Id, "t", [AppConstants.McpScopeRead, AppConstants.McpScopeWrite])).Token;
                }
            }

            return new Host { Factory = factory, Client = factory.CreateClient(), Jwt = jwt, Pat = pat };
        }

        public async ValueTask DisposeAsync() => await Factory.DisposeAsync();
    }
}
