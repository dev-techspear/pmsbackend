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

public class McpTaskWriteToolsTests
{
    [Fact]
    public async Task Unknown_fields_are_refused_and_create_uses_services()
    {
        await using var host = await Host.CreateAsync();

        using var refuseReq = Rpc(host.Pat,
            "{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"" + AppConstants.McpToolUpdateTask
            + "\",\"arguments\":{\"task_id\":1,\"fields_json\":\"{\\\"archived\\\":true}\"}}}");
        var refuseBody = ExtractJson(await (await host.Client.SendAsync(refuseReq)).Content.ReadAsStringAsync());
        Assert.True(refuseBody.Contains(AppConstants.McpUnknownFieldMessage), refuseBody);

        using var createReq = Rpc(host.Pat,
            "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"" + AppConstants.McpToolCreateTask
            + "\",\"arguments\":{\"task_name\":\"From MCP\",\"project_id\":" + host.ProjectId + ",\"task_list_id\":" + host.TaskListId + "}}}");
        var createBody = ExtractJson(await (await host.Client.SendAsync(createReq)).Content.ReadAsStringAsync());
        Assert.Contains("From MCP", createBody, StringComparison.Ordinal);

        using (var scope = host.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.True(await db.Tasks.AnyAsync(t => t.TaskName == "From MCP"));
        }
    }

    [Fact]
    public async Task Viewer_cannot_create_tasks_via_mcp()
    {
        await using var host = await Host.CreateAsync();
        using var req = Rpc(host.ViewerPat,
            "{\"jsonrpc\":\"2.0\",\"id\":3,\"method\":\"tools/call\",\"params\":{\"name\":\"" + AppConstants.McpToolCreateTask
            + "\",\"arguments\":{\"task_name\":\"Nope\",\"project_id\":" + host.ProjectId + "}}}");
        var body = ExtractJson(await (await host.Client.SendAsync(req)).Content.ReadAsStringAsync());
        Assert.DoesNotContain("\"task_name\":\"Nope\"", body, StringComparison.OrdinalIgnoreCase);
        using (var scope = host.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.False(await db.Tasks.AnyAsync(t => t.TaskName == "Nope"));
        }
    }

    private static string CallJson(int id, string tool, string argumentsJson) =>
        "{\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"method\":\"tools/call\",\"params\":{\"name\":\"" + tool + "\",\"arguments\":" + argumentsJson + "}}";

    [Fact]
    public async Task Update_task_applies_fields_json_and_refuses_a_wrong_type_without_changing_anything()
    {
        await using var host = await Host.CreateAsync();
        using var create = Rpc(host.Pat, CallJson(1, AppConstants.McpToolCreateTask,
            "{\"task_name\":\"Fields target\",\"project_id\":" + host.ProjectId + ",\"task_list_id\":" + host.TaskListId + "}"));
        await host.Client.SendAsync(create);
        int taskId;
        using (var scope = host.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            taskId = (await db.Tasks.FirstAsync(t => t.TaskName == "Fields target")).Id;
        }

        using var apply = Rpc(host.Pat, CallJson(2, AppConstants.McpToolUpdateTask,
            "{\"task_id\":" + taskId + ",\"fields_json\":\"{\\\"description\\\":\\\"set through json\\\"}\"}"));
        await host.Client.SendAsync(apply);
        using (var scope = host.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Equal("set through json", (await db.Tasks.FirstAsync(t => t.Id == taskId)).Description);
        }

        using var wrong = Rpc(host.Pat, CallJson(3, AppConstants.McpToolUpdateTask,
            "{\"task_id\":" + taskId + ",\"fields_json\":\"{\\\"description\\\":\\\"must not apply\\\",\\\"status_id\\\":\\\"abc\\\"}\"}"));
        var body = ExtractJson(await (await host.Client.SendAsync(wrong)).Content.ReadAsStringAsync());
        Assert.Contains(AppConstants.McpFieldInvalidMessage, body, StringComparison.Ordinal);
        using (var scope = host.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Equal("set through json", (await db.Tasks.FirstAsync(t => t.Id == taskId)).Description);
        }
    }

    [Fact]
    public async Task Create_task_saves_hours_billing_type_and_fills_assignees()
    {
        await using var host = await Host.CreateAsync();
        var userId = await UserIdAsync(host);

        await CallAsync(host, AppConstants.McpToolCreateTask, new
        {
            task_name = "Hours create", project_id = host.ProjectId, task_list_id = host.TaskListId,
            assignee_id = userId, estimated_hours = 12.5m, billing_type = "Internal",
        });
        await CallAsync(host, AppConstants.McpToolCreateTask, new { task_name = "Defaults", project_id = host.ProjectId });

        var saved = await TaskAsync(host, "Hours create");
        Assert.Equal(12.5m, saved.EstimatedHours);
        Assert.Equal("Internal", saved.BillingType);
        Assert.Equal([userId], saved.Assignees.Select(u => u.Id));
        var plain = await TaskAsync(host, "Defaults");
        Assert.Null(plain.EstimatedHours);
        Assert.Equal(AppConstants.TaskBillingTypeBillable, plain.BillingType);
        Assert.Empty(plain.Assignees);
    }

    [Fact]
    public async Task Bulk_create_saves_hours_billing_type_and_fills_assignees()
    {
        await using var host = await Host.CreateAsync();
        var userId = await UserIdAsync(host);

        await CallAsync(host, AppConstants.McpToolBulkCreateTasks, new
        {
            project_id = host.ProjectId, task_list_id = host.TaskListId,
            tasks_json = JsonSerializer.Serialize(new[] { new { task_name = "Hours bulk", assignee_id = userId, estimated_hours = 3.25m, billing_type = "Non-Billable" } }),
        });

        var saved = await TaskAsync(host, "Hours bulk");
        Assert.Equal(3.25m, saved.EstimatedHours);
        Assert.Equal("Non-Billable", saved.BillingType);
        Assert.Equal([userId], saved.Assignees.Select(u => u.Id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Update_task_saves_hours_billing_type_and_assignees_and_leaves_them_when_not_sent(bool throughFieldsJson)
    {
        await using var host = await Host.CreateAsync();
        var userId = await UserIdAsync(host);
        await CallAsync(host, AppConstants.McpToolCreateTask, new { task_name = "Hours update", project_id = host.ProjectId });
        var id = (await TaskAsync(host, "Hours update")).Id;

        object args = throughFieldsJson
            ? new { task_id = id, fields_json = JsonSerializer.Serialize(new { assignee_id = userId, estimated_hours = 8m, billing_type = "Non-Billable" }) }
            : new { task_id = id, assignee_id = userId, estimated_hours = 8m, billing_type = "Non-Billable" };
        await CallAsync(host, AppConstants.McpToolUpdateTask, args);
        await CallAsync(host, AppConstants.McpToolUpdateTask, new { task_id = id, description = "only this" });

        var saved = await TaskAsync(host, "Hours update");
        Assert.Equal("only this", saved.Description);
        Assert.Equal(8m, saved.EstimatedHours);
        Assert.Equal("Non-Billable", saved.BillingType);
        Assert.Equal([userId], saved.Assignees.Select(u => u.Id));
    }

    [Theory]
    [InlineData("\"estimated_hours\":-1", "estimated_hours")]
    [InlineData("\"estimated_hours\":100000000", "estimated_hours")]
    [InlineData("\"estimated_hours\":\"ten\"", "estimated_hours")]
    [InlineData("\"billing_type\":\"Free\"", "billing_type")]
    public async Task A_bad_hours_or_billing_value_saves_nothing(string badField, string fieldName)
    {
        await using var host = await Host.CreateAsync();
        await CallAsync(host, AppConstants.McpToolCreateTask, new { task_name = "Guarded", project_id = host.ProjectId });
        var id = (await TaskAsync(host, "Guarded")).Id;

        var update = await CallAsync(host, AppConstants.McpToolUpdateTask,
            new { task_id = id, fields_json = "{\"description\":\"must not apply\"," + badField + "}" });
        var bulk = await CallAsync(host, AppConstants.McpToolBulkCreateTasks,
            new { project_id = host.ProjectId, tasks_json = "[{\"task_name\":\"Never A\"},{\"task_name\":\"Never B\"," + badField + "}]" });

        Assert.Contains(AppConstants.McpFieldInvalidMessage + ": " + fieldName, update, StringComparison.Ordinal);
        Assert.Contains(AppConstants.McpFieldInvalidMessage + ": " + fieldName, bulk, StringComparison.Ordinal);
        Assert.Null((await TaskAsync(host, "Guarded")).Description);
        using var scope = host.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.False(await db.Tasks.AnyAsync(t => t.TaskName.StartsWith("Never")));
    }

    [Fact]
    public async Task Dry_run_shows_hours_and_billing_type_and_writes_nothing()
    {
        await using var host = await Host.CreateAsync();
        await CallAsync(host, AppConstants.McpToolCreateTask, new { task_name = "Dry target", project_id = host.ProjectId });
        var id = (await TaskAsync(host, "Dry target")).Id;
        var values = new { estimated_hours = 6.5m, billing_type = "Internal" };

        var bodies = new[]
        {
            await CallAsync(host, AppConstants.McpToolCreateTask, new { task_name = "Dry new", values.estimated_hours, values.billing_type, dryRun = true }),
            await CallAsync(host, AppConstants.McpToolUpdateTask, new { task_id = id, values.estimated_hours, values.billing_type, dryRun = true }),
            await CallAsync(host, AppConstants.McpToolBulkCreateTasks,
                new { tasks_json = JsonSerializer.Serialize(new[] { new { task_name = "Dry bulk", values.estimated_hours, values.billing_type } }), dryRun = true }),
        };

        Assert.All(bodies, body =>
        {
            Assert.Contains("6.5", body, StringComparison.Ordinal);
            Assert.Contains("Internal", body, StringComparison.Ordinal);
        });
        Assert.Null((await TaskAsync(host, "Dry target")).EstimatedHours);
        using var scope = host.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(["Dry target"], await db.Tasks.Where(t => t.TaskName.StartsWith("Dry")).Select(t => t.TaskName).ToListAsync());
    }

    private static async System.Threading.Tasks.Task<string> CallAsync(Host host, string tool, object arguments)
    {
        using var req = Rpc(host.Pat, CallJson(1, tool, JsonSerializer.Serialize(arguments)));
        return ExtractJson(await (await host.Client.SendAsync(req)).Content.ReadAsStringAsync());
    }

    private static async System.Threading.Tasks.Task<PMS.Domain.Entities.Task> TaskAsync(Host host, string name)
    {
        using var scope = host.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.Tasks.Include(t => t.Assignees).SingleAsync(t => t.TaskName == name);
    }

    private static async System.Threading.Tasks.Task<int> UserIdAsync(Host host)
    {
        using var scope = host.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.Users.OrderBy(u => u.Id).Select(u => u.Id).FirstAsync();
    }

    [Fact]
    public async Task Bulk_create_keeps_every_field_and_a_bad_item_creates_nothing()
    {
        await using var host = await Host.CreateAsync();

        using var good = Rpc(host.Pat, CallJson(1, AppConstants.McpToolBulkCreateTasks,
            "{\"project_id\":" + host.ProjectId + ",\"task_list_id\":" + host.TaskListId
            + ",\"tasks_json\":\"[{\\\"task_name\\\":\\\"Bulk A\\\",\\\"description\\\":\\\"first\\\",\\\"tags\\\":\\\"alpha\\\"}]\"}"));
        await host.Client.SendAsync(good);
        using (var scope = host.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var row = await db.Tasks.FirstAsync(t => t.TaskName == "Bulk A");
            Assert.Equal("first", row.Description);
            Assert.Equal("alpha", row.Tags);
        }

        using var bad = Rpc(host.Pat, CallJson(2, AppConstants.McpToolBulkCreateTasks,
            "{\"project_id\":" + host.ProjectId + ",\"task_list_id\":" + host.TaskListId
            + ",\"tasks_json\":\"[{\\\"task_name\\\":\\\"Bulk B\\\"},{\\\"task_name\\\":\\\"Bulk C\\\",\\\"priority_id\\\":\\\"high\\\"}]\"}"));
        var body = ExtractJson(await (await host.Client.SendAsync(bad)).Content.ReadAsStringAsync());
        Assert.Contains(AppConstants.McpFieldInvalidMessage, body, StringComparison.Ordinal);
        using (var scope = host.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.False(await db.Tasks.AnyAsync(t => t.TaskName == "Bulk B" || t.TaskName == "Bulk C"));
        }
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
        public required string Pat { get; init; }
        public required string ViewerPat { get; init; }
        public required int ProjectId { get; init; }
        public required int TaskListId { get; init; }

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
            string viewerPat;
            int projectId;
            int taskListId;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var pats = scope.ServiceProvider.GetRequiredService<IPersonalAccessTokenService>();
                var active = await db.UserStatuses.FirstAsync(s => s.Name == "Active");
                var writer = new Role
                {
                    Name = "McpTaskWriter",
                    Description = "x",
                    Permissions = "{\"mcp-use\":true,\"proj-view\":\"All\",\"task-view\":\"All\",\"task-create\":true,\"task-edit\":\"All\",\"user-view\":true,\"issue-view\":\"All\",\"milestone-view\":\"All\",\"time-view\":\"All\"}",
                };
                var viewer = new Role
                {
                    Name = "McpTaskViewer",
                    Description = "x",
                    Permissions = "{\"mcp-use\":true,\"proj-view\":\"All\",\"task-view\":\"All\",\"task-create\":false,\"task-edit\":\"None\",\"user-view\":true}",
                };
                db.Roles.AddRange(writer, viewer);
                await db.SaveChangesAsync();
                var alpha = TestSupport.NewUser("writer@mcptask.test", writer.Id, active.Id, false);
                var viewUser = TestSupport.NewUser("viewer@mcptask.test", viewer.Id, active.Id, false);
                db.Users.AddRange(alpha, viewUser);
                await db.SaveChangesAsync();

                var project = TestSupport.NewProject("MCP Write Proj", alpha.Id);
                project.PublicId = "PRJ-MCPW1";
                db.Projects.Add(project);
                await db.SaveChangesAsync();
                var list = new TaskList { Name = "Backlog", ProjectId = project.Id };
                db.TaskLists.Add(list);
                await db.SaveChangesAsync();
                projectId = project.Id;
                taskListId = list.Id;

                pat = (await pats.CreateAsync(alpha.Id, "w", [AppConstants.McpScopeRead, AppConstants.McpScopeWrite])).Token;
                viewerPat = (await pats.CreateAsync(viewUser.Id, "v", [AppConstants.McpScopeRead, AppConstants.McpScopeWrite])).Token;
            }

            return new Host
            {
                Factory = factory,
                Client = factory.CreateClient(),
                Pat = pat,
                ViewerPat = viewerPat,
                ProjectId = projectId,
                TaskListId = taskListId,
            };
        }

        public async ValueTask DisposeAsync() => await Factory.DisposeAsync();
    }
}
