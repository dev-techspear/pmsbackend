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

public class McpHostTests
{
    [Fact]
    public async Task Client_can_list_tools_and_call_ping()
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

        string jwt;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var tokens = scope.ServiceProvider.GetRequiredService<ITokenService>();
            var active = await db.UserStatuses.FirstAsync(s => s.Name == "Active");
            var admin = await db.Roles.FirstAsync(r => r.Name == AppConstants.RoleAdmin);
            var user = TestSupport.NewUser("mcp-host@test", admin.Id, active.Id, false);
            db.Users.Add(user);
            await db.SaveChangesAsync();
            jwt = tokens.GenerateAccessToken(user);
        }

        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        client.DefaultRequestHeaders.Accept.ParseAdd("text/event-stream");

        using (var listReq = new HttpRequestMessage(HttpMethod.Post, AppConstants.McpPath)
        {
            Content = new StringContent(
                """{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}""",
                Encoding.UTF8,
                "application/json"),
        })
        {
            var listRes = await client.SendAsync(listReq);
            Assert.Equal(HttpStatusCode.OK, listRes.StatusCode);
            var listBody = await listRes.Content.ReadAsStringAsync();
            Assert.Contains(AppConstants.McpToolPing, listBody, StringComparison.Ordinal);
            using var listDoc = JsonDocument.Parse(ExtractJson(listBody));
            var names = listDoc.RootElement.GetProperty("result").GetProperty("tools")
                .EnumerateArray().Select(t => t.GetProperty("name").GetString()).OrderBy(n => n).ToArray();
            Assert.Equal(new[] { AppConstants.McpToolPing }, names);
        }

        using (var callReq = new HttpRequestMessage(HttpMethod.Post, AppConstants.McpPath)
        {
            Content = new StringContent(
                """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"ping","arguments":{}}}""",
                Encoding.UTF8,
                "application/json"),
        })
        {
            var callRes = await client.SendAsync(callReq);
            Assert.Equal(HttpStatusCode.OK, callRes.StatusCode);
            var callBody = await callRes.Content.ReadAsStringAsync();
            Assert.Contains(AppConstants.McpToolPingResult, callBody, StringComparison.Ordinal);
        }
    }

    private static string ExtractJson(string body)
    {
        // Streamable HTTP may return SSE; take the data line or the raw JSON body.
        if (body.TrimStart().StartsWith('{')) return body;
        foreach (var line in body.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                return trimmed["data:".Length..].Trim();
        }
        return body;
    }
}
