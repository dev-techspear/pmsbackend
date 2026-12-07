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
using Microsoft.Extensions.Logging.Abstractions;
using PMS.Application.Common;
using PMS.Application.Common.Interfaces;
using PMS.Application.Services.Implementations;
using PMS.Domain.Constants;
using PMS.Domain.Entities;
using PMS.Infrastructure.Data;
using PMS.Infrastructure.Services;
using Task = System.Threading.Tasks.Task;

namespace PMS.Tests;

/// <summary>BD050: the task-list page API (paged, sorted, filtered) and the rules that keep task lists consistent.</summary>
public class TaskListPageTests
{
    // Sort key -> the JSON field that carries the same value, so the order can be checked on the response.
    private static readonly Dictionary<string, string> ResponseFieldFor = new()
    {
        ["name"] = "name", ["project"] = "project_name", ["milestone"] = "milestone_name",
        ["task_count"] = "task_count", ["created_at"] = "created_at", ["updated_at"] = "updated_at",
    };

    public static TheoryData<string> EverySortField()
    {
        var data = new TheoryData<string>();
        foreach (var key in ListSort.TaskLists.Keys) data.Add(key);
        return data;
    }

    [Fact]
    public void Every_sort_key_has_a_response_field_to_check_it_against()
    {
        Assert.Equal(ListSort.TaskLists.Keys.ToHashSet(), ResponseFieldFor.Keys.ToHashSet());
    }

    [Theory]
    [MemberData(nameof(EverySortField))]
    public async Task Every_allowlisted_field_sorts_both_ways_in_order(string field)
    {
        await using var host = await Host.CreateAsync();
        foreach (var dir in new[] { "asc", "desc" })
        {
            var (status, body) = await host.GetAsync($"/api/v1/tasklists?page=1&page_size=100&sort={field}:{dir}");
            Assert.Equal(HttpStatusCode.OK, status);
            var items = body.GetProperty("items").EnumerateArray().ToList();
            Assert.Equal(Host.Lists, items.Count);
            var keys = items.Select(i => i.GetProperty(ResponseFieldFor[field]))
                .Select(v => v.ValueKind switch
                {
                    JsonValueKind.Number => v.GetDecimal().ToString("000000000.0000"),
                    JsonValueKind.Null => "", // nulls sort first ascending (SQL Server and EF in-memory agree)
                    _ => v.GetString()!,
                }).ToList();
            var sorted = dir == "asc" ? keys.OrderBy(k => k, StringComparer.Ordinal) : keys.OrderByDescending(k => k, StringComparer.Ordinal);
            Assert.True(sorted.SequenceEqual(keys), $"{field}:{dir} not in order: {string.Join(" | ", keys)}");
        }
    }

    [Fact]
    public async Task Page_carries_names_counts_and_pagination()
    {
        await using var host = await Host.CreateAsync();
        var (status, body) = await host.GetAsync("/api/v1/tasklists?page=2&page_size=5&sort=name:asc");
        Assert.Equal(HttpStatusCode.OK, status);
        var p = body.GetProperty("pagination");
        Assert.Equal((2, 5, Host.Lists, 3), (p.GetProperty("page").GetInt32(), p.GetProperty("page_size").GetInt32(),
            p.GetProperty("total_items").GetInt32(), p.GetProperty("total_pages").GetInt32()));
        var row = body.GetProperty("items")[0];
        Assert.False(string.IsNullOrEmpty(row.GetProperty("project_name").GetString()));
        Assert.True(row.TryGetProperty("task_count", out _));

        var counted = (await host.GetAsync("/api/v1/tasklists?page=1&page_size=100&search=List 00")).Body
            .GetProperty("items").EnumerateArray().Single(i => i.GetProperty("name").GetString() == "List 00");
        Assert.Equal(3, counted.GetProperty("task_count").GetInt32()); // three tasks seeded, one deleted task not counted
    }

    [Fact]
    public async Task Filters_by_project_milestone_and_search()
    {
        await using var host = await Host.CreateAsync();
        int Total(JsonElement b) => b.GetProperty("pagination").GetProperty("total_items").GetInt32();
        Assert.Equal(Host.ListsInFirstProject, Total((await host.GetAsync($"/api/v1/tasklists?page=1&project_id={host.FirstProjectId}")).Body));
        Assert.Equal(1, Total((await host.GetAsync($"/api/v1/tasklists?page=1&milestone_id={host.MilestoneId}")).Body));
        Assert.Equal(1, Total((await host.GetAsync("/api/v1/tasklists?page=1&search=list 07")).Body));
        Assert.Equal(Host.Lists - Host.ListsInFirstProject, Total((await host.GetAsync("/api/v1/tasklists?page=1&search=second")).Body)); // matches project name
    }

    [Fact]
    public async Task Without_paging_params_the_old_array_is_returned()
    {
        await using var host = await Host.CreateAsync();
        var (status, body) = await host.GetAsync($"/api/v1/tasklists?project_id={host.FirstProjectId}");
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(JsonValueKind.Array, body.ValueKind);
        Assert.Equal(Host.ListsInFirstProject, body.GetArrayLength());
    }

    [Fact]
    public async Task Bad_paging_and_sort_are_one_400()
    {
        await using var host = await Host.CreateAsync();
        var (status, _) = await host.GetAsync("/api/v1/tasklists?page=0&page_size=500&sort=nope:asc");
        Assert.Equal(HttpStatusCode.BadRequest, status);
    }

    [Fact]
    public async Task Create_without_project_name_or_with_another_projects_milestone_is_one_400_listing_each_problem()
    {
        await using var host = await Host.CreateAsync();

        var (status, text) = await host.SendAsync(HttpMethod.Post, "/api/v1/tasklists", new { name = " " });
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Contains(AppConstants.TaskListProjectRequiredMessage, text);
        Assert.Contains(AppConstants.TaskListNameRequiredMessage, text);

        (status, text) = await host.SendAsync(HttpMethod.Post, "/api/v1/tasklists", new { project_id = 999999, name = "x" });
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Contains(AppConstants.TaskListProjectNotFoundMessage, text);

        // The milestone belongs to the first project; the list is being made in the second.
        (status, text) = await host.SendAsync(HttpMethod.Post, "/api/v1/tasklists",
            new { project_id = host.SecondProjectId, name = "x", milestone_id = host.MilestoneId });
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Contains(AppConstants.TaskListMilestoneMismatchMessage, text);

        (status, _) = await host.SendAsync(HttpMethod.Post, "/api/v1/tasklists",
            new { project_id = host.FirstProjectId, name = "ok", milestone_id = host.MilestoneId });
        Assert.Equal(HttpStatusCode.Created, status);
    }

    [Fact]
    public async Task Update_cannot_attach_another_projects_milestone_or_blank_the_name()
    {
        await using var host = await Host.CreateAsync();
        var (status, text) = await host.SendAsync(HttpMethod.Put, $"/api/v1/tasklists/{host.ListInSecondProjectId}",
            new { name = "", milestone_id = host.MilestoneId });
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Contains(AppConstants.TaskListMilestoneMismatchMessage, text);
        Assert.Contains(AppConstants.TaskListNameRequiredMessage, text);
    }

    [Fact]
    public async Task Deleting_a_list_that_still_has_tasks_is_409_and_keeps_it_an_empty_list_deletes()
    {
        await using var host = await Host.CreateAsync();
        var (status, text) = await host.SendAsync(HttpMethod.Delete, $"/api/v1/tasklists/{host.ListWithTasksId}");
        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Contains(string.Format(AppConstants.TaskListHasTasksMessage, 3), text);
        Assert.Equal(HttpStatusCode.OK, (await host.GetAsync($"/api/v1/tasklists/{host.ListWithTasksId}")).Status);

        (status, _) = await host.SendAsync(HttpMethod.Delete, $"/api/v1/tasklists/{host.EmptyListId}");
        Assert.Equal(HttpStatusCode.NoContent, status);
        Assert.Equal(HttpStatusCode.NotFound, (await host.GetAsync($"/api/v1/tasklists/{host.EmptyListId}")).Status);
    }

    [Fact]
    public async Task Paged_list_only_shows_lists_of_projects_the_user_can_see()
    {
        using var db = TestSupport.NewContext();
        var (_, employee, freelancer, active, _) = await TestSupport.SeedRolesAsync(db, TestSupport.FreelancerPermissionsAssociated);
        var boss = TestSupport.NewUser("boss@x.com", employee.Id, active.Id);
        var free = TestSupport.NewUser("free@x.com", freelancer.Id, active.Id, external: true);
        db.Users.AddRange(boss, free);
        await db.SaveChangesAsync();
        var mine = TestSupport.NewProject("Mine", ownerId: boss.Id);
        mine.TeamMembers.Add(new ProjectMember { UserId = free.Id });
        var other = TestSupport.NewProject("Other", ownerId: boss.Id);
        db.Projects.AddRange(mine, other);
        await db.SaveChangesAsync();
        db.TaskLists.AddRange(new TaskList { ProjectId = mine.Id, Name = "seen" }, new TaskList { ProjectId = other.Id, Name = "hidden" });
        await db.SaveChangesAsync();

        var scope = new AccessScope(db);
        await scope.LoadAsync(free.Id);
        var service = new TaskListService(NullLogger<TaskListService>.Instance, db, scope);

        var all = await service.GetTaskListPageAsync(null, null, null, 0, 100, null);
        Assert.Equal(new[] { "seen" }, all.Items.Select(i => i.Name).ToArray());
        Assert.Equal(1, all.Total);
        var filtered = await service.GetTaskListPageAsync(other.Id, null, null, 0, 100, null); // a filter cannot widen scope
        Assert.Empty(filtered.Items);
    }

    private sealed class Host : IAsyncDisposable
    {
        public const int Lists = 12;
        public const int ListsInFirstProject = 7;
        public required WebApplicationFactory<Program> Factory { get; init; }
        public required HttpClient Client { get; init; }
        public required string Jwt { get; init; }
        public int FirstProjectId { get; init; }
        public int SecondProjectId { get; init; }
        public int MilestoneId { get; init; }
        public int ListWithTasksId { get; init; }
        public int EmptyListId { get; init; }
        public int ListInSecondProjectId { get; init; }

        public async Task<(HttpStatusCode Status, JsonElement Body)> GetAsync(string url)
        {
            var (status, text) = await SendAsync(HttpMethod.Get, url);
            if (status != HttpStatusCode.OK) return (status, default);
            return (status, JsonDocument.Parse(text).RootElement.GetProperty("data").Clone());
        }

        public async Task<(HttpStatusCode, string)> SendAsync(HttpMethod method, string url, object? body = null)
        {
            using var req = new HttpRequestMessage(method, url);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Jwt);
            if (body != null) req.Content = JsonContent.Create(body);
            using var res = await Client.SendAsync(req);
            return (res.StatusCode, await res.Content.ReadAsStringAsync());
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
            var tokens = scope.ServiceProvider.GetRequiredService<ITokenService>();
            var active = await db.UserStatuses.FirstAsync(s => s.Name == "Active");
            var adminRole = await db.Roles.FirstAsync(r => r.Name == AppConstants.RoleAdmin);
            var admin = TestSupport.NewUser("admin@tl.test", adminRole.Id, active.Id, false);
            db.Users.Add(admin);
            await db.SaveChangesAsync();

            var first = TestSupport.NewProject("Alpha first", admin.Id);
            var second = TestSupport.NewProject("Beta second", admin.Id);
            db.Projects.AddRange(first, second);
            await db.SaveChangesAsync();
            var milestone = new Milestone { PublicId = "MLS-T1", MilestoneName = "Go live", ProjectId = first.Id };
            db.Milestones.Add(milestone);
            await db.SaveChangesAsync();

            var rnd = new Random(11);
            var day = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc);
            var lists = new List<TaskList>();
            for (var i = 0; i < Lists; i++)
            {
                var tl = new TaskList
                {
                    ProjectId = i < ListsInFirstProject ? first.Id : second.Id,
                    MilestoneId = i == 1 ? milestone.Id : null,
                    Name = $"List {i:00}",
                    CreatedAt = day.AddDays(rnd.Next(30)),
                    UpdatedAt = i % 3 == 0 ? null : day.AddDays(rnd.Next(30)),
                };
                lists.Add(tl);
            }
            db.TaskLists.AddRange(lists);
            await db.SaveChangesAsync();

            // Task counts differ per list: list i gets (i % 4) tasks, list 00 gets 3 plus one deleted task.
            for (var i = 0; i < Lists; i++)
                for (var n = 0; n < (i == 0 ? 3 : i % 4); n++)
                    db.Tasks.Add(Withlist(TestSupport.NewTask($"t{i}-{n}", lists[i].ProjectId), lists[i].Id));
            var gone = Withlist(TestSupport.NewTask("deleted", first.Id), lists[0].Id);
            gone.IsDeleted = true;
            db.Tasks.Add(gone);
            await db.SaveChangesAsync();

            return new Host
            {
                Factory = factory, Client = factory.CreateClient(), Jwt = tokens.GenerateAccessToken(admin),
                FirstProjectId = first.Id, SecondProjectId = second.Id, MilestoneId = milestone.Id,
                ListWithTasksId = lists[0].Id, EmptyListId = lists[4].Id, ListInSecondProjectId = lists[ListsInFirstProject].Id,
            };
        }

        private static PMS.Domain.Entities.Task Withlist(PMS.Domain.Entities.Task t, int listId)
        {
            t.TaskListId = listId;
            return t;
        }

        public async ValueTask DisposeAsync() => await Factory.DisposeAsync();
    }
}
