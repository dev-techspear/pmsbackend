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
/// The rules the call-tool filter enforces on /mcp: a read-only personal access token can call only read-only tools,
/// and a user without mcp-use gets nothing, even with a valid token.
/// </summary>
public class McpAccessFilterTests
{
    private const string WriterPerms =
        "\"proj-view\":\"All\",\"task-view\":\"All\",\"task-create\":true,\"task-edit\":\"All\",\"milestone-create\":true,\"milestone-edit\":\"All\",\"tasklist-create\":true";

    [Fact]
    public async Task Read_only_token_is_refused_on_every_tool_that_is_not_marked_read_only()
    {
        await using var host = await Host.CreateAsync();

        using var list = Rpc(host.ReadOnlyPat, """{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}""");
        using var listDoc = JsonDocument.Parse(ExtractJson(await (await host.Client.SendAsync(list)).Content.ReadAsStringAsync()));
        var tools = listDoc.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray().ToArray();
        var writes = tools.Where(t => !(t.TryGetProperty("annotations", out var a)
                && a.TryGetProperty("readOnlyHint", out var r) && r.GetBoolean()))
            .Select(t => t.GetProperty("name").GetString()!).ToArray();
        Assert.NotEmpty(writes);

        foreach (var name in writes)
        {
            using var call = Rpc(host.ReadOnlyPat, Call(name));
            var body = ExtractJson(await (await host.Client.SendAsync(call)).Content.ReadAsStringAsync());
            Assert.True(body.Contains(AppConstants.McpTokenReadOnlyMessage, StringComparison.Ordinal),
                $"{name} was not refused for a read-only token: {body}");
        }

        using var read = Rpc(host.ReadOnlyPat, Call(AppConstants.McpToolWhoami));
        var readBody = ExtractJson(await (await host.Client.SendAsync(read)).Content.ReadAsStringAsync());
        Assert.DoesNotContain(AppConstants.McpTokenReadOnlyMessage, readBody, StringComparison.Ordinal);
        Assert.Contains("readonly@mcpfilter.test", readBody, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task User_without_mcp_use_is_refused_even_with_a_valid_write_token()
    {
        await using var host = await Host.CreateAsync();

        foreach (var name in new[] { AppConstants.McpToolWhoami, AppConstants.McpToolCreateTask })
        {
            using var call = Rpc(host.NoMcpUsePat, Call(name));
            var body = ExtractJson(await (await host.Client.SendAsync(call)).Content.ReadAsStringAsync());
            Assert.True(body.Contains(AppConstants.McpUseRequiredMessage, StringComparison.Ordinal),
                $"{name} was not refused without mcp-use: {body}");
        }
    }

    private static string Call(string tool) =>
        "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"" + tool + "\",\"arguments\":{}}}";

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
        public required string ReadOnlyPat { get; init; }
        public required string NoMcpUsePat { get; init; }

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

            string readOnlyPat;
            string noUsePat;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var pats = scope.ServiceProvider.GetRequiredService<IPersonalAccessTokenService>();
                var active = await db.UserStatuses.FirstAsync(s => s.Name == "Active");
                var withUse = new Role { Name = "McpFilterWithUse", Description = "x", Permissions = "{\"mcp-use\":true," + WriterPerms + "}" };
                var withoutUse = new Role { Name = "McpFilterWithoutUse", Description = "x", Permissions = "{" + WriterPerms + "}" };
                db.Roles.AddRange(withUse, withoutUse);
                await db.SaveChangesAsync();
                var a = TestSupport.NewUser("readonly@mcpfilter.test", withUse.Id, active.Id, false);
                var b = TestSupport.NewUser("nouse@mcpfilter.test", withoutUse.Id, active.Id, false);
                db.Users.AddRange(a, b);
                await db.SaveChangesAsync();
                readOnlyPat = (await pats.CreateAsync(a.Id, "ro", [AppConstants.McpScopeRead])).Token;
                noUsePat = (await pats.CreateAsync(b.Id, "nouse", [AppConstants.McpScopeRead, AppConstants.McpScopeWrite])).Token;
            }

            return new Host { Factory = factory, Client = factory.CreateClient(), ReadOnlyPat = readOnlyPat, NoMcpUsePat = noUsePat };
        }

        public async ValueTask DisposeAsync() => await Factory.DisposeAsync();
    }
}
