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
using PMS.Application.Common;
using PMS.Application.Common.Interfaces;
using PMS.Domain.Constants;
using PMS.Domain.Entities;
using PMS.Infrastructure.Data;
using Task = System.Threading.Tasks.Task;

namespace PMS.Tests;

/// <summary>BD045: ?page, ?page_size and ?sort on Projects, Tasks and Issues, sorted in the database.</summary>
public class ListContractTests
{
    public static TheoryData<string, string> EverySortField()
    {
        var data = new TheoryData<string, string>();
        foreach (var (route, map) in Resources)
            foreach (var key in map.Keys) data.Add(route, key);
        return data;
    }

    private static readonly (string Route, IReadOnlyDictionary<string, System.Linq.Expressions.LambdaExpression> Map)[] Resources =
    [
        ("/api/v1/projects", ListSort.Projects),
        ("/api/v1/tasks", ListSort.Tasks),
        ("/api/v1/issues", ListSort.Issues),
    ];

    [Theory]
    [MemberData(nameof(EverySortField))]
    public async Task Every_allowlisted_field_sorts_both_ways_in_order(string route, string field)
    {
        await using var host = await Host.CreateAsync();
        foreach (var dir in new[] { "asc", "desc" })
        {
            var (status, items, _) = await host.GetAsync($"{route}?page=1&page_size=100&sort={field}:{dir}");
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Equal(Host.Rows, items.Count);
            // Where the response carries the same field as a plain value, check it really is in order.
            var values = items.Select(i => i.TryGetProperty(field, out var v) ? v : default).ToList();
            if (values.All(v => v.ValueKind is JsonValueKind.String or JsonValueKind.Number))
            {
                var keys = values.Select(v => v.ValueKind == JsonValueKind.Number ? v.GetDecimal().ToString("000000000.0000") : v.GetString()!).ToList();
                var sorted = dir == "asc" ? keys.OrderBy(k => k, StringComparer.Ordinal) : keys.OrderByDescending(k => k, StringComparer.Ordinal);
                Assert.True(sorted.SequenceEqual(keys), $"{route} {field}:{dir} not in order: {string.Join(" | ", keys)}");
            }
        }
    }

    [Theory]
    [InlineData("/api/v1/projects")]
    [InlineData("/api/v1/tasks")]
    [InlineData("/api/v1/issues")]
    public async Task Pages_carry_pagination_and_cover_every_row_once(string route)
    {
        await using var host = await Host.CreateAsync();
        var seen = new List<int>();
        for (var page = 1; page <= 3; page++)
        {
            var (status, items, pagination) = await host.GetAsync($"{route}?page={page}&page_size=10&sort=created_at:asc");
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Equal(page, pagination.GetProperty("page").GetInt32());
            Assert.Equal(10, pagination.GetProperty("page_size").GetInt32());
            Assert.Equal(Host.Rows, pagination.GetProperty("total_items").GetInt32());
            Assert.Equal(3, pagination.GetProperty("total_pages").GetInt32());
            Assert.Equal(page < 3 ? 10 : Host.Rows - 20, items.Count);
            seen.AddRange(items.Select(i => i.GetProperty("id").GetInt32()));
        }
        Assert.Equal(Host.Rows, seen.Distinct().Count()); // equal created_at values still page without repeats (id tie-break)
    }

    [Theory]
    [InlineData("/api/v1/projects")]
    [InlineData("/api/v1/tasks")]
    [InlineData("/api/v1/issues")]
    public async Task Bad_page_size_page_and_sort_are_one_400_listing_every_problem(string route)
    {
        await using var host = await Host.CreateAsync();
        using var req = new HttpRequestMessage(HttpMethod.Get, $"{route}?page=0&page_size={AppConstants.ListMaxPageSize + 1}&sort=nope:asc,created_at:sideways");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", host.Jwt);
        using var res = await host.Client.SendAsync(req);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        var body = await res.Content.ReadAsStringAsync();
        Assert.Contains(AppConstants.ListPageInvalidMessage, body);
        Assert.Contains(AppConstants.ListPageSizeInvalidMessage, body);
        Assert.Contains(AppConstants.ListSortUnknownFieldMessage + " 'nope'", body);
        Assert.Contains(AppConstants.ListSortBadDirectionMessage, body);
    }

    [Theory]
    [InlineData("/api/v1/projects")]
    [InlineData("/api/v1/tasks")]
    [InlineData("/api/v1/issues")]
    public async Task Old_skip_limit_calls_still_return_newest_first(string route)
    {
        await using var host = await Host.CreateAsync();
        var (status, items, _) = await host.GetAsync($"{route}?skip=5&limit=7");
        Assert.Equal(HttpStatusCode.OK, status);
        var ids = items.Select(i => i.GetProperty("id").GetInt32()).ToList();
        Assert.Equal(7, ids.Count);
        Assert.Equal(ids.OrderByDescending(i => i), ids);
    }

    private sealed class Host : IAsyncDisposable
    {
        public const int Rows = 25;
        public required WebApplicationFactory<Program> Factory { get; init; }
        public required HttpClient Client { get; init; }
        public required string Jwt { get; init; }

        public async Task<(HttpStatusCode, List<JsonElement>, JsonElement)> GetAsync(string url)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Jwt);
            using var res = await Client.SendAsync(req);
            var text = await res.Content.ReadAsStringAsync();
            if (res.StatusCode != HttpStatusCode.OK) return (res.StatusCode, [], default);
            var data = JsonDocument.Parse(text).RootElement.GetProperty("data");
            return (res.StatusCode, data.GetProperty("items").EnumerateArray().ToList(), data.GetProperty("pagination").Clone());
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

            string jwt;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var tokens = scope.ServiceProvider.GetRequiredService<ITokenService>();
                var active = await db.UserStatuses.FirstAsync(s => s.Name == "Active");
                var adminRole = await db.Roles.FirstAsync(r => r.Name == AppConstants.RoleAdmin);
                var admin = TestSupport.NewUser("admin@list.test", adminRole.Id, active.Id, false);
                db.Users.Add(admin);
                await db.SaveChangesAsync();

                var statuses = db.MasterLookups.Where(m => m.Category == "TaskStatus").Select(m => m.Id).ToList();
                var priorities = db.MasterLookups.Where(m => m.Category == "TaskPriority").Select(m => m.Id).ToList();
                var day = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
                var rnd = new Random(7);
                for (var i = 0; i < Rows; i++)
                {
                    var p = TestSupport.NewProject($"Project {rnd.Next(1000):000}", admin.Id);
                    p.ExpectedStartDate = day.AddDays(rnd.Next(60));
                    p.CreatedAt = day.AddDays(i % 4); // repeated values: the id tie-break must keep pages stable
                    db.Projects.Add(p);
                }
                await db.SaveChangesAsync();
                var projectId = db.Projects.First().Id;
                for (var i = 0; i < Rows; i++)
                {
                    var t = TestSupport.NewTask($"Task {rnd.Next(1000):000}", projectId, admin.Id);
                    t.StatusId = statuses[rnd.Next(statuses.Count)];
                    t.PriorityId = priorities[rnd.Next(priorities.Count)];
                    t.DueDate = day.AddDays(rnd.Next(90));
                    t.EstimatedHours = rnd.Next(40);
                    t.Duration = rnd.Next(10);
                    t.CreatedAt = day.AddDays(i % 4);
                    db.Tasks.Add(t);
                    db.Issues.Add(new Issue
                    {
                        PublicId = "ISS-" + Guid.NewGuid().ToString("N")[..8], BugName = $"Bug {rnd.Next(1000):000}",
                        ProjectId = projectId, DueDate = day.AddDays(rnd.Next(90)), CreatedAt = day.AddDays(i % 4),
                    });
                }
                await db.SaveChangesAsync();
                jwt = tokens.GenerateAccessToken(admin);
            }
            return new Host { Factory = factory, Client = factory.CreateClient(), Jwt = jwt };
        }

        public async ValueTask DisposeAsync() => await Factory.DisposeAsync();
    }
}
