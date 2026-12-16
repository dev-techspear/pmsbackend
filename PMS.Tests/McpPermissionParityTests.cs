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
using PMS.API.Security;
using PMS.Application.Common.Interfaces;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;
using PMS.Domain.Entities;
using PMS.Infrastructure.Data;
using Task = System.Threading.Tasks.Task;

namespace PMS.Tests;

/// <summary>
/// SC009: nobody can do more through the MCP than on the PMS screens. The population of tools is queried from the
/// running server (never a hand-written list), every tool is checked against the permission its REST route needs,
/// and a role matrix calls every tool as five identities and asserts each cell.
/// </summary>
public class McpPermissionParityTests
{
    // The REST route that does the same thing as each tool. A registered tool missing here fails the suite.
    private static readonly Dictionary<string, (string Controller, string Method, string Path)?> RestEquivalent = new()
    {
        [AppConstants.McpToolPing] = null, // no data, no REST equivalent
        [AppConstants.McpToolWriteProbe] = null, // test-only tool, touches no project data
        [AppConstants.McpToolWhoami] = ("Users", "GET", "/api/v1/users/me"),
        [AppConstants.McpToolLookups] = ("Masters", "GET", "/api/v1/masters"),
        [AppConstants.McpToolProjects] = ("Projects", "GET", "/api/v1/projects"),
        [AppConstants.McpToolProjectGet] = ("Projects", "GET", "/api/v1/projects/1"),
        [AppConstants.McpToolProjectSummary] = ("Projects", "GET", "/api/v1/projects/1"),
        [AppConstants.McpToolTasks] = ("Tasks", "GET", "/api/v1/tasks"),
        [AppConstants.McpToolTaskGet] = ("Tasks", "GET", "/api/v1/tasks/1"),
        [AppConstants.McpToolMyWork] = ("Tasks", "GET", "/api/v1/tasks"),
        [AppConstants.McpToolTaskLists] = ("TaskLists", "GET", "/api/v1/task-lists"),
        [AppConstants.McpToolMilestones] = ("Milestones", "GET", "/api/v1/milestones"),
        [AppConstants.McpToolIssues] = ("Issues", "GET", "/api/v1/issues"),
        [AppConstants.McpToolTimeLogs] = ("TimeLogs", "GET", "/api/v1/time-logs"),
        [AppConstants.McpToolUsers] = ("Users", "GET", "/api/v1/users"),
        [AppConstants.McpToolCreateTask] = ("Tasks", "POST", "/api/v1/tasks"),
        [AppConstants.McpToolBulkCreateTasks] = ("Tasks", "POST", "/api/v1/tasks"),
        [AppConstants.McpToolUpdateTask] = ("Tasks", "PUT", "/api/v1/tasks/1"),
        [AppConstants.McpToolChangeStatus] = ("Tasks", "PUT", "/api/v1/tasks/1"),
        [AppConstants.McpToolAssign] = ("Tasks", "PUT", "/api/v1/tasks/1"),
        [AppConstants.McpToolSetDates] = ("Tasks", "PUT", "/api/v1/tasks/1"),
        [AppConstants.McpToolSetPriority] = ("Tasks", "PUT", "/api/v1/tasks/1"),
        [AppConstants.McpToolAddComment] = ("Tasks", "PUT", "/api/v1/tasks/1"),
        [AppConstants.McpToolChangeProjectStatus] = ("Projects", "PUT", "/api/v1/projects/1"),
        [AppConstants.McpToolPlaceTask] = ("Tasks", "PUT", "/api/v1/tasks/1"),
        [AppConstants.McpToolCreateMilestone] = ("Milestones", "POST", "/api/v1/milestones"),
        [AppConstants.McpToolUpdateMilestone] = ("Milestones", "PUT", "/api/v1/milestones/1"),
        [AppConstants.McpToolCreateTaskList] = ("TaskLists", "POST", "/api/v1/task-lists"),
        [AppConstants.McpToolUpdateTaskList] = ("TaskLists", "PUT", "/api/v1/task-lists/1"),
    };

    [Fact]
    public async Task Every_registered_tool_needs_the_same_permission_as_its_rest_route()
    {
        await using var host = await Host.CreateAsync();
        var registered = await host.RegisteredToolsAsync();
        Assert.NotEmpty(registered);

        var problems = new List<string>();
        foreach (var tool in registered)
        {
            if (!RestEquivalent.TryGetValue(tool, out var rest)) { problems.Add($"{tool}: no REST equivalent listed in this test"); continue; }
            if (!AppConstants.McpToolPermissions.TryGetValue(tool, out var table)) { problems.Add($"{tool}: not in the permission table"); continue; }
            var restPerm = rest == null ? null : ExternalPermissionMap.RequiredPermission(rest.Value.Controller, rest.Value.Method, rest.Value.Path);
            if (restPerm == ExternalPermissionMap.Allowed) restPerm = null;
            if (rest != null && restPerm == null && table != null && rest.Value.Controller is not ("Masters" or "Users"))
                problems.Add($"{tool}: REST route has no permission but table requires {table}");
            else if (restPerm != table) problems.Add($"{tool}: table needs '{table}', REST route needs '{restPerm}'");
        }
        Assert.True(problems.Count == 0, string.Join("; ", problems));
        Assert.Equal(registered.Count, registered.Count(t => RestEquivalent.ContainsKey(t))); // every tool was actually checked
    }

    [Fact]
    public async Task Role_matrix_over_every_tool_for_admin_and_internal_and_external_users_with_and_without_the_permission()
    {
        await using var host = await Host.CreateAsync();
        var registered = await host.RegisteredToolsAsync();
        var cells = 0;
        var wrong = new List<string>();

        foreach (var tool in registered)
        {
            var required = AppConstants.McpToolPermissions[tool];
            foreach (var who in new[] { "admin", "internal-with", "internal-without", "external-with", "external-without" })
            {
                var denied = await host.IsDeniedAsync(who, tool, required);
                var expectDenied = required != null && who is "internal-without" or "external-without";
                cells++;
                if (denied != expectDenied) wrong.Add($"{tool}/{who}: expected {(expectDenied ? "denied" : "allowed")}");
            }
        }

        Assert.Equal(registered.Count * 5, cells); // no tool ran zero cells
        Assert.True(wrong.Count == 0, string.Join("; ", wrong));
    }

    [Fact]
    public async Task Named_cases_from_the_acceptance_criteria()
    {
        await using var host = await Host.CreateAsync();
        // An Employee without user-view cannot call `users`.
        Assert.True(await host.IsDeniedAsync("internal-without", AppConstants.McpToolUsers, AppConstants.PermUserView));
        // No tool creates or deletes a project, and the only one that edits a project changes its status (BD051).
        var registered = await host.RegisteredToolsAsync();
        Assert.DoesNotContain(registered, t => t.Contains("project", StringComparison.OrdinalIgnoreCase)
            && (t.Contains("create") || t.Contains("update") || t.Contains("delete")));
        Assert.DoesNotContain(AppConstants.McpToolPermissions.Values, p => p is AppConstants.PermProjectCreate or AppConstants.PermProjectDelete);
        Assert.Equal([AppConstants.McpToolChangeProjectStatus],
            AppConstants.McpToolPermissions.Where(t => t.Value == AppConstants.PermProjectEdit).Select(t => t.Key));
        // No tool deletes anything.
        Assert.DoesNotContain(registered, t => t.Contains("delete", StringComparison.OrdinalIgnoreCase) || t.Contains("remove", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_freelancer_with_task_view_gets_through_the_mcp_exactly_the_tasks_the_screens_return()
    {
        await using var host = await Host.CreateAsync();

        using var rest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/tasks?limit=100");
        rest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.Jwt["external-with"]);
        using var restRes = await host.Client.SendAsync(rest);
        Assert.Equal(HttpStatusCode.OK, restRes.StatusCode);
        var restNames = TaskNames(JsonDocument.Parse(await restRes.Content.ReadAsStringAsync()).RootElement);

        var mcpBody = await host.CallAsync("external-with", AppConstants.McpToolTasks, "{\"page_size\":50,\"project_id\":null,\"task_list_id\":null,\"status_id\":null,\"assignee_id\":null,\"search\":null}", AppConstants.PermTaskView);
        using var mcpDoc = JsonDocument.Parse(mcpBody);
        var text = mcpDoc.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!;
        Assert.StartsWith("{", text.TrimStart()); // an error line here means the call was refused
        var mcpNames = TaskNames(JsonDocument.Parse(text).RootElement);

        Assert.Contains(Host.VisibleTask, restNames);       // the fixture really shows them their own project's task
        Assert.DoesNotContain(Host.HiddenTask, restNames);  // and not another project's
        Assert.True(restNames.SetEquals(mcpNames), $"REST [{string.Join(",", restNames)}] vs MCP [{string.Join(",", mcpNames)}]");
    }

    private static HashSet<string> TaskNames(JsonElement root)
    {
        var names = new HashSet<string>();
        void Walk(JsonElement e)
        {
            if (e.ValueKind == JsonValueKind.Object)
                foreach (var p in e.EnumerateObject())
                {
                    if (p.Name.Replace("_", "").Equals("taskname", StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.String)
                        names.Add(p.Value.GetString()!.Replace("quoted_data:", ""));
                    Walk(p.Value);
                }
            else if (e.ValueKind == JsonValueKind.Array)
                foreach (var i in e.EnumerateArray()) Walk(i);
        }
        Walk(root);
        return names;
    }

    private sealed class Host : IAsyncDisposable
    {
        public const string VisibleTask = "parity-visible-task";
        public const string HiddenTask = "parity-hidden-task";

        public required WebApplicationFactory<Program> Factory { get; init; }
        public required HttpClient Client { get; init; }
        public required Dictionary<string, string> Jwt { get; init; }
        // PAT per (identity, permission); "admin" has one entry under "".
        public required Dictionary<string, string> Pat { get; init; }

        private static string Key(string who, string? perm) => who == "admin" ? "admin" : who + "|" + (perm ?? "none");

        public async Task<List<string>> RegisteredToolsAsync()
        {
            using var req = Rpc(Pat["admin"], """{"jsonrpc":"2.0","id":1,"method":"tools/list","params":{}}""");
            using var doc = JsonDocument.Parse(ExtractJson(await (await Client.SendAsync(req)).Content.ReadAsStringAsync()));
            return doc.RootElement.GetProperty("result").GetProperty("tools").EnumerateArray()
                .Select(t => t.GetProperty("name").GetString()!).ToList();
        }

        public async Task<string> CallAsync(string who, string tool, string args, string? perm = null)
        {
            var bearer = Pat[Key(who, perm)];
            using var req = Rpc(bearer, "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/call\",\"params\":{\"name\":\"" + tool + "\",\"arguments\":" + args + "}}");
            return ExtractJson(await (await Client.SendAsync(req)).Content.ReadAsStringAsync());
        }

        public async Task<bool> IsDeniedAsync(string who, string tool, string? perm)
        {
            var body = await CallAsync(who, tool, "{}", perm);
            return body.Contains(AppConstants.McpPermissionDeniedMessage, StringComparison.Ordinal);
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
                if (trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return trimmed["data:".Length..].Trim();
            }
            return body;
        }

        private static string Grant(string? perm) =>
            perm == null ? "{\"mcp-use\":true}"
            : "{\"mcp-use\":true,\"" + perm + "\":" + (perm.EndsWith("-view") ? "\"A\"" : "true") + "}";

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
                var adminRole = await db.Roles.FirstAsync(r => r.Name == AppConstants.RoleAdmin);

                async Task<User> AddUser(string email, Role role, bool external)
                {
                    var u = TestSupport.NewUser(email, role.Id, active.Id, external);
                    db.Users.Add(u);
                    await db.SaveChangesAsync();
                    return u;
                }

                var admin = await AddUser("admin@parity.test", adminRole, false);
                pat["admin"] = (await pats.CreateAsync(admin.Id, "p", [AppConstants.McpScopeRead, AppConstants.McpScopeWrite])).Token;

                // One role per distinct permission in the table, plus one role holding nothing but mcp-use.
                var permissions = AppConstants.McpToolPermissions.Values.Distinct().ToList();
                var n = 0;
                foreach (var perm in permissions)
                {
                    var with = new Role { Name = "ParityWith" + n, Description = "x", Permissions = Grant(perm) };
                    var without = new Role { Name = "ParityWithout" + n, Description = "x", Permissions = Grant(null) };
                    db.Roles.AddRange(with, without);
                    await db.SaveChangesAsync();
                    foreach (var (who, role, external) in new[]
                    {
                        ("internal-with", with, false), ("internal-without", without, false),
                        ("external-with", with, true), ("external-without", without, true),
                    })
                    {
                        var u = await AddUser($"{who}-{n}@parity.test", role, external);
                        // Write scope on every token so the scope check never decides a cell: only the permission does.
                        pat[Key(who, perm)] = (await pats.CreateAsync(u.Id, "p", [AppConstants.McpScopeRead, AppConstants.McpScopeWrite])).Token;
                    }
                    n++;
                }

                // Fixture for the data parity test: the external "with task-view" user is a member of one project only.
                var taskView = permissions.First(p => p == AppConstants.PermTaskView);
                var extUser = await db.Users.FirstAsync(u => u.Email == $"external-with-{permissions.IndexOf(taskView)}@parity.test");
                var boss = await AddUser("boss@parity.test", adminRole, false);
                var mine = TestSupport.NewProject("Parity mine", boss.Id);
                mine.TeamMembers.Add(new ProjectMember { UserId = extUser.Id });
                var other = TestSupport.NewProject("Parity other", boss.Id);
                db.Projects.AddRange(mine, other);
                await db.SaveChangesAsync();
                db.Tasks.AddRange(TestSupport.NewTask(VisibleTask, mine.Id), TestSupport.NewTask(HiddenTask, other.Id));
                await db.SaveChangesAsync();
                jwt["external-with"] = tokens.GenerateAccessToken(extUser);
            }

            return new Host { Factory = factory, Client = factory.CreateClient(), Jwt = jwt, Pat = pat };
        }

        public async ValueTask DisposeAsync() => await Factory.DisposeAsync();
    }
}
