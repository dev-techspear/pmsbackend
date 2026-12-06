using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PMS.Domain.Constants;
using PMS.Domain.Entities;
using PMS.Infrastructure.Data;
using Task = System.Threading.Tasks.Task;

namespace PMS.Tests;

/// <summary>The stored Admin role JSON is what the role screens display, so it must always be the full set, all true.</summary>
public class AdminRolePermissionsTests
{
    private static async Task<Dictionary<string, JsonElement>> AdminAfterSeed(string? stored)
    {
        using var db = TestSupport.NewContext();
        db.Roles.Add(new Role { Name = AppConstants.RoleAdmin, Description = "x", Permissions = stored! });
        await db.SaveChangesAsync();
        await DbInitializer.SeedAsync(db);
        var json = (await db.Roles.SingleAsync(r => r.Name == AppConstants.RoleAdmin)).Permissions;
        return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;
    }

    private static async Task<HashSet<string>> FullSet()
    {
        using var db = TestSupport.NewContext();
        await DbInitializer.SeedAsync(db); // no Admin row yet: seeds the canonical full set
        var json = (await db.Roles.SingleAsync(r => r.Name == AppConstants.RoleAdmin)).Permissions;
        return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!.Keys.ToHashSet();
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{\"proj-view\":false,\"task-view\":false,\"mcp-use\":false}")]
    [InlineData("{\"proj-view\":\"O\"}")]
    public async Task Admin_role_is_repaired_to_the_full_set_all_true(string stored)
    {
        var full = await FullSet();
        var admin = await AdminAfterSeed(stored);

        Assert.Equal(full, admin.Keys.ToHashSet());
        Assert.All(admin, kv => Assert.Equal(JsonValueKind.True, kv.Value.ValueKind));
    }

    [Fact]
    public async Task Full_set_covers_every_backend_permission_constant_that_the_role_screens_list()
    {
        var full = await FullSet();
        foreach (var id in new[]
        {
            AppConstants.PermProjectView, AppConstants.PermTaskView, AppConstants.PermChatView, AppConstants.PermChatPost,
            AppConstants.PermUserView, AppConstants.PermAuditView, AppConstants.PermAssistantUse, AppConstants.PermMcpUse,
        })
        {
            Assert.Contains(id, full);
        }
    }
}
