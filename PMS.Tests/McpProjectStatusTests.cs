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

/// <summary>BD051: change_project_status, run through the real /mcp endpoint.</summary>
public class McpProjectStatusTests
{
    [Fact]
    public async Task Sets_a_project_status_and_returns_the_project_with_its_status()
    {
        await using var host = await Host.CreateAsync();
        var target = host.Status("In Progress");

        var body = await host.CallAsync(host.Editor, host.Mine, target);

        Assert.Contains("status_master", body, StringComparison.Ordinal);
        Assert.Contains("In Progress", body, StringComparison.Ordinal);
        var project = await host.ProjectAsync(host.Mine);
        Assert.Equal(target, project.StatusId);
        Assert.Equal(host.Status("Active"), project.PreviousStatusId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_status_that_is_not_a_project_status_is_refused_and_nothing_changes(bool taskStatus)
    {
        await using var host = await Host.CreateAsync();
        var bad = taskStatus ? host.TaskStatusId : 999_999;

        var body = await host.CallAsync(host.Editor, host.Mine, bad);

        Assert.Contains("That is not a project status", body, StringComparison.Ordinal);
        Assert.Equal(host.Status("Active"), (await host.ProjectAsync(host.Mine)).StatusId);
    }

    [Fact]
    public async Task A_caller_without_proj_edit_is_refused()
    {
        await using var host = await Host.CreateAsync();

        var body = await host.CallAsync(host.Viewer, host.Mine, host.Status("On Hold"));

        Assert.Contains(AppConstants.McpPermissionDeniedMessage, body, StringComparison.Ordinal);
        Assert.Equal(host.Status("Active"), (await host.ProjectAsync(host.Mine)).StatusId);
    }

    [Fact]
    public async Task A_caller_with_proj_edit_but_no_access_to_the_project_is_refused()
    {
        await using var host = await Host.CreateAsync();

        var body = await host.CallAsync(host.Associate, host.NotMine, host.Status("On Hold"));

        Assert.Contains(AppConstants.ProjectNotFoundMessage, body, StringComparison.Ordinal);
        Assert.Equal(host.Status("Active"), (await host.ProjectAsync(host.NotMine)).StatusId);
        // Positive control: the same caller can change the project they belong to.
        await host.CallAsync(host.Associate, host.Mine, host.Status("On Hold"));
        Assert.Equal(host.Status("On Hold"), (await host.ProjectAsync(host.Mine)).StatusId);
    }

    [Fact]
    public async Task Dry_run_writes_nothing_and_says_what_would_change()
    {
        await using var host = await Host.CreateAsync();
        var target = host.Status("Completed");

        var body = await host.CallAsync(host.Editor, host.Mine, target, ",\"dryRun\":true");

        Assert.Contains($"change_project_status={host.Mine} status_id={target}", body, StringComparison.Ordinal);
        Assert.Equal(host.Status("Active"), (await host.ProjectAsync(host.Mine)).StatusId);
        Assert.Equal(0, await host.WritesCountedAsync());
    }

    [Fact]
    public async Task The_same_idempotency_key_writes_once_and_counts_once_against_the_daily_cap()
    {
        await using var host = await Host.CreateAsync();
        const string key = ",\"idempotencyKey\":\"bd051-1\"";

        await host.CallAsync(host.Editor, host.Mine, host.Status("On Hold"), key);
        await host.CallAsync(host.Editor, host.Mine, host.Status("Completed"), key);

        Assert.Equal(host.Status("On Hold"), (await host.ProjectAsync(host.Mine)).StatusId);
        Assert.Equal(1, await host.WritesCountedAsync());
    }

    private sealed class Host : IAsyncDisposable
    {
        public required WebApplicationFactory<Program> Factory { get; init; }
        public required HttpClient Client { get; init; }
        public required string Editor { get; init; }
        public required string Viewer { get; init; }
        public required string Associate { get; init; }
        public required int Mine { get; init; }
        public required int NotMine { get; init; }
        public required int TaskStatusId { get; init; }
        public required Dictionary<string, int> ProjectStatuses { get; init; }

        public int Status(string label) => ProjectStatuses[label];

        public async Task<string> CallAsync(string pat, int projectId, int statusId, string extra = "")
        {
            var json = "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"" + AppConstants.McpToolChangeProjectStatus
                + "\",\"arguments\":{\"project_id\":" + projectId + ",\"status_id\":" + statusId + extra + "}}}";
            using var req = new HttpRequestMessage(HttpMethod.Post, AppConstants.McpPath)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", pat);
            req.Headers.Accept.ParseAdd("application/json");
            req.Headers.Accept.ParseAdd("text/event-stream");
            var body = await (await Client.SendAsync(req)).Content.ReadAsStringAsync();
            if (!body.TrimStart().StartsWith('{'))
                body = body.Split('\n').Select(l => l.Trim()).First(l => l.StartsWith("data:", StringComparison.Ordinal))["data:".Length..];
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;
        }

        public async Task<Project> ProjectAsync(int id)
        {
            using var scope = Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            return await db.Projects.AsNoTracking().FirstAsync(p => p.Id == id);
        }

        public async Task<int> WritesCountedAsync()
        {
            using var scope = Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            return await db.McpUsageDaily.SumAsync(u => u.WriteCount);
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

            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var pats = scope.ServiceProvider.GetRequiredService<IPersonalAccessTokenService>();
            var active = await db.UserStatuses.FirstAsync(s => s.Name == "Active");
            var statuses = await db.MasterLookups.Where(m => m.Category == AppConstants.CategoryProjectStatus)
                .ToDictionaryAsync(m => m.Label, m => m.Id);
            var taskStatus = await db.MasterLookups.FirstAsync(m => m.Category == "TaskStatus");

            async Task<User> AddUser(string name, string permissions)
            {
                var role = new Role { Name = name, Description = "x", Permissions = permissions };
                db.Roles.Add(role);
                await db.SaveChangesAsync();
                var user = TestSupport.NewUser(name + "@status.test", role.Id, active.Id, false);
                db.Users.Add(user);
                await db.SaveChangesAsync();
                return user;
            }
            async Task<string> Token(User u) =>
                (await pats.CreateAsync(u.Id, "t", [AppConstants.McpScopeRead, AppConstants.McpScopeWrite])).Token;

            var editor = await AddUser("StatusEditor", "{\"mcp-use\":true,\"proj-view\":\"All\",\"proj-edit\":true}");
            var viewer = await AddUser("StatusViewer", "{\"mcp-use\":true,\"proj-view\":\"All\"}");
            var associate = await AddUser("StatusAssociate", "{\"mcp-use\":true,\"proj-view\":\"A\",\"proj-edit\":true}");

            var mine = TestSupport.NewProject("Status mine", editor.Id);
            mine.StatusId = statuses["Active"];
            mine.TeamMembers.Add(new ProjectMember { UserId = associate.Id });
            var notMine = TestSupport.NewProject("Status other", editor.Id);
            notMine.StatusId = statuses["Active"];
            db.Projects.AddRange(mine, notMine);
            await db.SaveChangesAsync();

            return new Host
            {
                Factory = factory,
                Client = factory.CreateClient(),
                Editor = await Token(editor),
                Viewer = await Token(viewer),
                Associate = await Token(associate),
                Mine = mine.Id,
                NotMine = notMine.Id,
                TaskStatusId = taskStatus.Id,
                ProjectStatuses = statuses,
            };
        }

        public async ValueTask DisposeAsync() => await Factory.DisposeAsync();
    }
}
