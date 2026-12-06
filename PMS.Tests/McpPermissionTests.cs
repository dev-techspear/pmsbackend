using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PMS.API.Security;
using PMS.Application.Common.Interfaces;
using PMS.Domain.Constants;
using PMS.Domain.Entities;
using PMS.Infrastructure.Data;
using Task = System.Threading.Tasks.Task;

namespace PMS.Tests;

/// <summary>MCP token management needs the mcp-use permission (Admin always has it), for internal and external users.</summary>
public class McpPermissionTests
{
    [Fact]
    public async Task Mcp_tokens_are_usable_only_with_mcp_use_or_as_admin()
    {
        var dbName = Guid.NewGuid().ToString();
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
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

        var tokens = new Dictionary<string, string>();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var tokenService = scope.ServiceProvider.GetRequiredService<ITokenService>();
            var active = await db.UserStatuses.FirstAsync(s => s.Name == "Active");
            var admin = await db.Roles.FirstAsync(r => r.Name == AppConstants.RoleAdmin);
            var without = new Role { Name = "NoMcp", Description = "x", Permissions = "{\"proj-view\":true}" };
            var with = new Role { Name = "WithMcp", Description = "x", Permissions = "{\"mcp-use\":true}" };
            db.Roles.AddRange(without, with);
            await db.SaveChangesAsync();

            foreach (var (key, role, external) in new[]
            {
                ("admin", admin, false), ("int-without", without, false), ("int-with", with, false),
                ("ext-without", without, true), ("ext-with", with, true),
            })
            {
                var user = TestSupport.NewUser(key + "@mcp.test", role.Id, active.Id, external);
                db.Users.Add(user);
                await db.SaveChangesAsync();
                tokens[key] = tokenService.GenerateAccessToken(user);
            }
        }

        var client = factory.CreateClient();
        async Task<HttpStatusCode> ListTokens(string who)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/mcp/tokens");
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokens[who]);
            return (await client.SendAsync(req)).StatusCode;
        }

        Assert.Equal(HttpStatusCode.OK, await ListTokens("admin"));
        Assert.Equal(HttpStatusCode.OK, await ListTokens("int-with"));
        Assert.Equal(HttpStatusCode.OK, await ListTokens("ext-with"));
        Assert.Equal(HttpStatusCode.Forbidden, await ListTokens("int-without"));
        Assert.Equal(HttpStatusCode.Forbidden, await ListTokens("ext-without"));
    }

    [Fact]
    public async Task An_existing_admin_role_gets_mcp_use_without_losing_its_other_permissions()
    {
        using var db = TestSupport.NewContext();
        db.Roles.Add(new Role { Name = AppConstants.RoleAdmin, Description = "x", Permissions = "{\"proj-view\":true,\"audit-view\":true,\"assistant-use\":true}" });
        db.Roles.Add(new Role { Name = AppConstants.RoleEmployee, Description = "x", Permissions = "{\"task-view\":true}" });
        await db.SaveChangesAsync();

        await DbInitializer.SeedAsync(db);

        var admin = (await db.Roles.SingleAsync(r => r.Name == AppConstants.RoleAdmin)).Permissions;
        Assert.Contains("\"proj-view\":true", admin);
        Assert.Contains("\"audit-view\":true", admin);
        Assert.Contains("\"assistant-use\":true", admin);
        Assert.Contains("\"mcp-use\":true", admin);
        JsonDocument.Parse(admin);

        var employee = (await db.Roles.SingleAsync(r => r.Name == AppConstants.RoleEmployee)).Permissions;
        Assert.Equal("{\"task-view\":true}", employee);
        Assert.DoesNotContain(AppConstants.PermMcpUse, employee);
    }

    [Fact]
    public void Permissions_manifest_lists_mcp_use_and_stays_valid_json()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "permissions.manifest.json")))
            root = root.Parent;
        Assert.NotNull(root);
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(root!.FullName, "permissions.manifest.json")));
        var mcp = doc.RootElement.GetProperty("modules").EnumerateArray()
            .Single(m => m.GetProperty("key").GetString() == "mcp");
        Assert.Equal("MCP", mcp.GetProperty("name").GetString());
        Assert.False(mcp.GetProperty("supportsLevels").GetBoolean());
        Assert.Equal(new[] { "use" }, mcp.GetProperty("actions").EnumerateArray().Select(a => a.GetString()).ToArray());
    }

    [Fact]
    public void ExternalPermissionMap_returns_mcp_use_for_McpTokens()
    {
        Assert.Equal(AppConstants.PermMcpUse, ExternalPermissionMap.RequiredPermission("McpTokens", "GET", "/api/v1/mcp/tokens"));
        Assert.Equal(AppConstants.PermMcpUse, ExternalPermissionMap.RequiredPermission("McpTokens", "POST", "/api/v1/mcp/tokens"));
        Assert.Equal(AppConstants.PermMcpUse, ExternalPermissionMap.RequiredPermission("McpTokens", "DELETE", "/api/v1/mcp/tokens/1"));
    }
}
