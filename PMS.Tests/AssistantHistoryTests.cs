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
using PMS.Application.Common.Interfaces;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;
using PMS.Domain.Entities;
using PMS.Infrastructure.Data;
using Task = System.Threading.Tasks.Task;

namespace PMS.Tests;

public class AssistantHistoryTests
{
    [Fact]
    public async Task A_user_cannot_read_or_clear_another_users_session()
    {
        await using var host = await Host.StartAsync();

        var first = await host.GetAsync(host.Alpha);
        Assert.Equal(HttpStatusCode.OK, first.Status);
        Assert.Equal(0, first.Messages.GetArrayLength());
        var again = await host.GetAsync(host.Alpha);
        Assert.Equal(first.SessionId, again.SessionId);

        await host.AppendAsync(host.AlphaId, "alpha-only-message");

        var other = await host.GetAsync(host.Beta);
        Assert.NotEqual(first.SessionId, other.SessionId);
        Assert.Equal(0, other.Messages.GetArrayLength());
        Assert.DoesNotContain("alpha-only-message", other.Body);

        var cleared = await host.DeleteAsync(host.Beta);
        Assert.Equal(HttpStatusCode.OK, cleared.Status);
        Assert.NotEqual(other.SessionId, cleared.SessionId);
        Assert.Equal(0, cleared.Messages.GetArrayLength());

        var still = await host.GetAsync(host.Alpha);
        Assert.Equal(first.SessionId, still.SessionId);
        Assert.Equal("alpha-only-message", still.Messages[0].GetProperty("content").GetString());
    }

    [Fact]
    public async Task Get_returns_the_last_messages_oldest_first_and_delete_starts_a_new_session()
    {
        await using var host = await Host.StartAsync();
        await host.AppendAsync(host.AlphaId, "one", AppConstants.AssistantRoleUser, null);
        await host.AppendAsync(host.AlphaId, "two", AppConstants.AssistantRoleAssistant, AppConstants.AssistantResponseChat, """{"kind":"projects"}""");

        var page = await host.GetAsync(host.Alpha);
        Assert.Equal("one", page.Messages[0].GetProperty("content").GetString());
        Assert.Equal("two", page.Messages[1].GetProperty("content").GetString());
        Assert.Equal(AppConstants.AssistantResponseChat, page.Messages[1].GetProperty("response_type").GetString());
        Assert.Equal(AppConstants.AssistantDataProjects, page.Messages[1].GetProperty("data").GetProperty("kind").GetString());
        Assert.Contains("\"session_id\"", page.Body);
        Assert.Contains("\"response_type\"", page.Body);
        Assert.DoesNotContain("\"SessionId\"", page.Body);

        using (var scope = host.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.AssistantPendingOperations.Add(new AssistantPendingOperation
            {
                SessionId = page.SessionId,
                UserId = host.AlphaId,
                FormType = AppConstants.AssistantFormCreateTask,
                PayloadJson = "{}",
                ExpiresAt = DateTime.UtcNow.AddMinutes(AppConstants.AssistantPendingOperationMinutes),
                CreatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        var fresh = await host.DeleteAsync(host.Alpha);
        Assert.NotEqual(page.SessionId, fresh.SessionId);
        Assert.Equal(0, fresh.Messages.GetArrayLength());
        using (var scope = host.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Equal(0, await db.AssistantMessages.CountAsync(m => m.SessionId == page.SessionId));
            Assert.Equal(0, await db.AssistantPendingOperations.CountAsync(o => o.UserId == host.AlphaId));
        }
    }

    [Fact]
    public async Task The_session_ends_after_the_idle_window_and_the_model_window_is_capped()
    {
        await using var host = await Host.StartAsync();
        var created = await host.GetAsync(host.Alpha);
        for (var i = 0; i < AppConstants.AssistantHistoryTurns + 1; i++)
            await host.AppendAsync(host.AlphaId, "turn-" + i.ToString(System.Globalization.CultureInfo.InvariantCulture));

        var page = await host.GetAsync(host.Alpha);
        Assert.Equal(AppConstants.AssistantHistoryTurns + 1, page.Messages.GetArrayLength());
        Assert.Equal("turn-0", page.Messages[0].GetProperty("content").GetString());

        IReadOnlyList<PMS.Application.DTOs.Assistant.LlmMessage> turns;
        using (var scope = host.Factory.Services.CreateScope())
        {
            var history = scope.ServiceProvider.GetRequiredService<IAssistantHistoryService>();
            turns = await history.LoadRecentTurnsAsync(host.AlphaId);
        }
        Assert.Equal(AppConstants.AssistantHistoryTurns, turns.Count);
        Assert.Equal("turn-1", turns[0].Content);
        Assert.Equal("turn-" + AppConstants.AssistantHistoryTurns, turns[^1].Content);

        using (var scope = host.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var session = await db.AssistantSessions.SingleAsync(s => s.Id == created.SessionId);
            session.LastActivityAt = DateTime.UtcNow.AddMinutes(-(AppConstants.AssistantSessionIdleMinutes + 1));
            await db.SaveChangesAsync();
        }

        var ended = await host.GetAsync(host.Alpha);
        Assert.NotEqual(created.SessionId, ended.SessionId);
        Assert.Equal(0, ended.Messages.GetArrayLength());
    }

    private sealed class Host : IAsyncDisposable
    {
        public required WebApplicationFactory<Program> Factory { get; init; }
        public required HttpClient Client { get; init; }
        public required string Alpha { get; init; }
        public required string Beta { get; init; }
        public required int AlphaId { get; init; }

        public static async Task<Host> StartAsync()
        {
            var dbName = Guid.NewGuid().ToString();
            var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                builder.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = "Server=unused;Database=unused;",
                    ["Assistant:Enabled"] = "true",
                    ["Assistant:Nvidia:ApiKey"] = "from-config",
                }));
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll(typeof(IDbContextOptionsConfiguration<ApplicationDbContext>));
                    services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
                    services.AddDbContext<ApplicationDbContext>(o => o.UseInMemoryDatabase(dbName));
                });
            });

            string alpha;
            string beta;
            int alphaId;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                var tokens = scope.ServiceProvider.GetRequiredService<ITokenService>();
                var active = await db.UserStatuses.FirstAsync(s => s.Name == "Active");
                var role = new Role
                {
                    Name = "HistoryUsers",
                    Description = "x",
                    Permissions = "{\"" + AppConstants.PermAssistantUse + "\":true}",
                };
                db.Roles.Add(role);
                await db.SaveChangesAsync();
                var first = TestSupport.NewUser("alpha@history.test", role.Id, active.Id);
                var second = TestSupport.NewUser("beta@history.test", role.Id, active.Id, external: true);
                db.Users.AddRange(first, second);
                await db.SaveChangesAsync();
                alpha = tokens.GenerateAccessToken(first);
                beta = tokens.GenerateAccessToken(second);
                alphaId = first.Id;
            }

            return new Host
            {
                Factory = factory,
                Client = factory.CreateClient(),
                Alpha = alpha,
                Beta = beta,
                AlphaId = alphaId,
            };
        }

        public async Task<SessionBody> GetAsync(string token) => await SendAsync(HttpMethod.Get, token);

        public async Task<SessionBody> DeleteAsync(string token) => await SendAsync(HttpMethod.Delete, token);

        public async Task AppendAsync(int userId, string content, string? role = null, string? responseType = null, string? dataJson = null)
        {
            using var scope = Factory.Services.CreateScope();
            var history = scope.ServiceProvider.GetRequiredService<IAssistantHistoryService>();
            await history.AppendAsync(userId, role ?? AppConstants.AssistantRoleUser, content, responseType, dataJson);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await Factory.DisposeAsync();
        }

        private async Task<SessionBody> SendAsync(HttpMethod method, string token)
        {
            using var request = new HttpRequestMessage(method, "/api/v1/assistant/session");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var response = await Client.SendAsync(request);
            var body = await response.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(body);
            var data = doc.RootElement.GetProperty("data");
            return new SessionBody(response.StatusCode, body, data.GetProperty("session_id").GetInt32(), data.GetProperty("messages").Clone());
        }
    }

    private sealed record SessionBody(HttpStatusCode Status, string Body, int SessionId, JsonElement Messages);
}
