using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PMS.Application;
using PMS.Application.DTOs.Assistant;
using PMS.Application.Common;
using PMS.Application.Common.Interfaces;
using PMS.Application.Services.Assistant.Tools;
using PMS.Application.Services.Implementations;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;
using PMS.Domain.Entities;
using PMS.Infrastructure.Data;
using Task = System.Threading.Tasks.Task;

namespace PMS.Tests;

public class AssistantToolsTests
{
    private const string HiddenHash = "hash-should-not-leak";
    private const string HiddenSync = "sync-secret-value";
    private const string HiddenDescription = "secret-description-should-not-leak";

    [Fact]
    public async Task The_registry_is_exactly_the_nine_tools()
    {
        using var world = await World.BuildAsync();
        var registry = await world.ToolsFor(world.Admin);

        Assert.Equal(
            new[]
            {
                AppConstants.AssistantToolMyDetails,
                AppConstants.AssistantToolMyPermissions,
                AppConstants.AssistantToolProjects,
                AppConstants.AssistantToolTasks,
                AppConstants.AssistantToolTaskLists,
                AppConstants.AssistantToolIssues,
                AppConstants.AssistantToolMilestones,
                AppConstants.AssistantToolTimeLogs,
                AppConstants.AssistantToolRequestForm,
            },
            registry.Definitions.Select(d => d.Name).ToArray());
    }

    [Fact]
    public async Task The_registry_is_registered_for_the_application()
    {
        using var db = TestSupport.NewContext();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddSingleton<IApplicationDbContext>(db);
        services.AddApplicationServices();

        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var registry = scope.ServiceProvider.GetRequiredService<IAssistantToolRegistry>();

        Assert.Equal(AppConstants.AssistantToolResultCap, 25);
        Assert.Equal(9, registry.Definitions.Count);
        Assert.Equal(AppConstants.AssistantToolProjects, registry.Definitions.Single(d => d.Name == AppConstants.AssistantToolProjects).Name);
    }

    [Fact]
    public async Task My_details_returns_only_the_signed_in_user()
    {
        using var world = await World.BuildAsync();

        var owner = await world.Run(world.Owner, AppConstants.AssistantToolMyDetails);
        var item = Assert.Single(owner.Items);
        Assert.Equal(world.Owner.Email, item.Email);
        Assert.Equal(world.Owner.Id, item.Id);
        Assert.DoesNotContain(HiddenHash, JsonSerializer.Serialize(owner));
        Assert.DoesNotContain(world.Admin.Email, JsonSerializer.Serialize(owner));

        var external = await world.Run(world.External, AppConstants.AssistantToolMyDetails);
        Assert.Equal(world.External.Email, Assert.Single(external.Items).Email);
    }

    [Fact]
    public async Task My_permissions_returns_only_the_signed_in_users_levels()
    {
        using var world = await World.BuildAsync();

        var owner = await world.Run(world.Owner, AppConstants.AssistantToolMyPermissions);
        Assert.Contains(owner.Items, i => i.Key == AppConstants.PermProjectView && i.Level == AppConstants.ViewLevelOwned);
        Assert.Contains(owner.Items, i => i.Email == world.Owner.Email && i.IsAdmin == false);
        Assert.DoesNotContain(owner.Items, i => i.Key == AppConstants.PermAuditView);

        var admin = await world.Run(world.Admin, AppConstants.AssistantToolMyPermissions);
        Assert.Contains(admin.Items, i => i.Key == AppConstants.PermAuditView && i.Level == AppConstants.ViewLevelAll);
        Assert.Contains(admin.Items, i => i.IsAdmin == true && i.Email == world.Admin.Email);
    }

    [Fact]
    public async Task Projects_follow_view_level_and_filters()
    {
        using var world = await World.BuildAsync();

        var admin = await world.Run(world.Admin, AppConstants.AssistantToolProjects);
        Assert.Equal(AppConstants.AssistantDataProjects, admin.Kind);
        Assert.Equal(3, admin.Items.Count);
        Assert.False(admin.HasMore);
        Assert.DoesNotContain(HiddenSync, JsonSerializer.Serialize(admin));
        Assert.DoesNotContain(HiddenDescription, JsonSerializer.Serialize(admin));

        var owner = await world.Run(world.Owner, AppConstants.AssistantToolProjects);
        Assert.Equal(world.OwnerProject.PublicId, Assert.Single(owner.Items).PublicId);

        var external = await world.Run(world.External, AppConstants.AssistantToolProjects);
        Assert.Equal(world.ExternalProject.PublicId, Assert.Single(external.Items).PublicId);

        var mine = await world.Run(world.Admin, AppConstants.AssistantToolProjects, Scope(AppConstants.AssistantToolScopeMine));
        Assert.Equal(world.AdminProject.PublicId, Assert.Single(mine.Items).PublicId);

        var byName = await world.Run(world.Admin, AppConstants.AssistantToolProjects, Filter(AppConstants.AssistantToolArgName, "Owner Project"));
        Assert.Equal(world.OwnerProject.PublicId, Assert.Single(byName.Items).PublicId);

        var byPublicId = await world.Run(world.Admin, AppConstants.AssistantToolProjects, Filter(AppConstants.AssistantToolArgPublicId, world.OwnerProject.PublicId));
        Assert.Equal(world.OwnerProject.Id, Assert.Single(byPublicId.Items).Id);

        var byStatus = await world.Run(world.Admin, AppConstants.AssistantToolProjects, Filter(AppConstants.AssistantToolArgStatusId, 12));
        Assert.Equal(world.OwnerProject.PublicId, Assert.Single(byStatus.Items).PublicId);

        var byPriority = await world.Run(world.Admin, AppConstants.AssistantToolProjects, Filter(AppConstants.AssistantToolArgPriorityId, 23));
        Assert.Equal(world.OwnerProject.PublicId, Assert.Single(byPriority.Items).PublicId);

        var byPerson = await world.Run(world.Admin, AppConstants.AssistantToolProjects, Filter(AppConstants.AssistantToolArgPerson, world.Owner.Email));
        Assert.Equal(world.OwnerProject.PublicId, Assert.Single(byPerson.Items).PublicId);
    }

    [Fact]
    public async Task Tasks_follow_view_level_and_filters()
    {
        using var world = await World.BuildAsync();
        await AssertOwned(world, AppConstants.AssistantToolTasks, AppConstants.AssistantDataTasks, "TSK-ADMIN", "TSK-OWNER", "TSK-EXT");

        var byName = await world.Run(world.Admin, AppConstants.AssistantToolTasks, Filter(AppConstants.AssistantToolArgName, "Owner task"));
        Assert.Equal("TSK-OWNER", Assert.Single(byName.Items).PublicId);

        var byPerson = await world.Run(world.Admin, AppConstants.AssistantToolTasks, Filter(AppConstants.AssistantToolArgPerson, world.External.Email));
        Assert.Equal("TSK-EXT", Assert.Single(byPerson.Items).PublicId);
    }

    [Fact]
    public async Task Task_lists_follow_view_level_and_name()
    {
        using var world = await World.BuildAsync();
        await AssertOwned(world, AppConstants.AssistantToolTaskLists, AppConstants.AssistantDataTaskLists, "Admin list", "Owner list", "External list");

        var byName = await world.Run(world.Admin, AppConstants.AssistantToolTaskLists, Filter(AppConstants.AssistantToolArgName, "Owner list"));
        Assert.Equal("Owner list", Assert.Single(byName.Items).Name);

        var rejected = await world.Run(world.Admin, AppConstants.AssistantToolTaskLists, Filter(AppConstants.AssistantToolArgStatusId, 1));
        Assert.Equal(AppConstants.AssistantToolUnsupportedFilterMessage, rejected.Error);
    }

    [Fact]
    public async Task Issues_follow_view_level()
    {
        using var world = await World.BuildAsync();
        await AssertOwned(world, AppConstants.AssistantToolIssues, AppConstants.AssistantDataIssues, "ISS-ADMIN", "ISS-OWNER", "ISS-EXT");
    }

    [Fact]
    public async Task Milestones_follow_view_level()
    {
        using var world = await World.BuildAsync();
        await AssertOwned(world, AppConstants.AssistantToolMilestones, AppConstants.AssistantDataMilestones, "MLS-ADMIN", "MLS-OWNER", "MLS-EXT");
    }

    [Fact]
    public async Task Time_logs_follow_view_level()
    {
        using var world = await World.BuildAsync();
        await AssertOwned(world, AppConstants.AssistantToolTimeLogs, AppConstants.AssistantDataTimeLogs, "LOG-ADMIN", "LOG-OWNER", "LOG-EXT");

        var rejected = await world.Run(world.Admin, AppConstants.AssistantToolTimeLogs, Filter(AppConstants.AssistantToolArgPriorityId, 1));
        Assert.Equal(AppConstants.AssistantToolUnsupportedFilterMessage, rejected.Error);
    }

    [Fact]
    public async Task Results_stop_at_the_cap_and_say_when_more_exist()
    {
        using var db = TestSupport.NewContext();
        var (adminRole, employee, _, active, _) = await TestSupport.SeedRolesAsync(db);
        employee.Permissions = OwnedPermissions();
        var admin = TestSupport.NewUser("admin@x.com", adminRole.Id, active.Id);
        var owner = TestSupport.NewUser("owner.only@x.com", employee.Id, active.Id);
        db.Users.AddRange(admin, owner);
        await db.SaveChangesAsync();
        for (var i = 0; i < AppConstants.AssistantToolResultCap + 1; i++)
        {
            var project = TestSupport.NewProject($"Cap {i:00}", admin.Id);
            project.StatusId = 1;
            db.Projects.Add(project);
        }
        await db.SaveChangesAsync();

        using var world = new World { Db = db, Admin = admin, Owner = owner, External = owner, AdminProject = null!, OwnerProject = null!, ExternalProject = null! };
        var page = await world.Run(admin, AppConstants.AssistantToolProjects);
        Assert.Equal(AppConstants.AssistantToolResultCap, page.Items.Count);
        Assert.True(page.HasMore);

        var hidden = await world.Run(owner, AppConstants.AssistantToolProjects);
        Assert.Empty(hidden.Items);
    }

    [Fact]
    public async Task Bad_arguments_and_unknown_tools_are_errors()
    {
        using var world = await World.BuildAsync();

        var broken = await world.Run(world.Admin, AppConstants.AssistantToolProjects, "{");
        Assert.Equal(AppConstants.AssistantToolInvalidArgumentsMessage, broken.Error);

        var unknownArg = await world.Run(world.Admin, AppConstants.AssistantToolProjects, """{"delete":true}""");
        Assert.Equal(AppConstants.AssistantToolUnknownArgumentsMessage, unknownArg.Error);

        var missing = await world.Run(world.Admin, AppConstants.AssistantToolProjects, Filter(AppConstants.AssistantToolArgPerson, "nobody@x.com"));
        Assert.Equal(AppConstants.AssistantToolPersonNotFoundMessage, missing.Error);

        var ambiguous = await world.Run(world.Admin, AppConstants.AssistantToolProjects, Filter(AppConstants.AssistantToolArgPerson, "sam"));
        Assert.Equal(AppConstants.AssistantToolPersonAmbiguousMessage, ambiguous.Error);

        var unknownTool = await world.Run(world.Admin, "delete_database");
        Assert.Equal(AppConstants.AssistantToolUnknownToolMessage, unknownTool.Error);
        Assert.Empty(unknownTool.Items);
    }

    private static async Task AssertOwned(World world, string tool, string kind, string adminMarker, string ownerMarker, string externalMarker)
    {
        var admin = await world.Run(world.Admin, tool);
        Assert.False(admin.IsError);
        Assert.Equal(kind, admin.Kind);
        Assert.Equal(3, admin.Items.Count);
        Assert.Contains(admin.Items, i => i.PublicId == adminMarker || i.Name == adminMarker);

        var owner = await world.Run(world.Owner, tool);
        Assert.Equal(ownerMarker, Marker(Assert.Single(owner.Items)));

        var external = await world.Run(world.External, tool);
        Assert.Equal(externalMarker, Marker(Assert.Single(external.Items)));
    }

    private static string Marker(PMS.Application.DTOs.Assistant.AssistantToolItem item) => item.PublicId ?? item.Name ?? "";

    private static string Scope(string scope) =>
        "{\"" + AppConstants.AssistantToolArgScope + "\":\"" + scope + "\"}";

    private static string Filter(string name, string value) =>
        "{\"" + name + "\":\"" + value + "\"}";

    private static string Filter(string name, int value) =>
        "{\"" + name + "\":" + value.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}";

    private static string OwnedPermissions() => JsonSerializer.Serialize(new Dictionary<string, string>
    {
        [AppConstants.PermProjectView] = AppConstants.ViewLevelOwned,
        [AppConstants.PermTaskView] = AppConstants.ViewLevelOwned,
        [AppConstants.PermIssueView] = AppConstants.ViewLevelOwned,
        [AppConstants.PermMilestoneView] = AppConstants.ViewLevelOwned,
        [AppConstants.PermTimeView] = AppConstants.ViewLevelOwned,
    });

    private sealed class World : IDisposable
    {
        public required ApplicationDbContext Db { get; init; }
        public required User Admin { get; init; }
        public required User Owner { get; init; }
        public required User External { get; init; }
        public required Project AdminProject { get; init; }
        public required Project OwnerProject { get; init; }
        public required Project ExternalProject { get; init; }

        public static async Task<World> BuildAsync()
        {
            var db = TestSupport.NewContext();
            var (adminRole, employee, _, active, _) = await TestSupport.SeedRolesAsync(db);
            adminRole.Permissions = JsonSerializer.Serialize(new Dictionary<string, string>
            {
                [AppConstants.PermProjectView] = AppConstants.ViewLevelAll,
                [AppConstants.PermAuditView] = AppConstants.ViewLevelAll,
            });
            employee.Permissions = OwnedPermissions();
            await db.SaveChangesAsync();

            var admin = TestSupport.NewUser("admin@x.com", adminRole.Id, active.Id, passwordHash: HiddenHash);
            var owner = TestSupport.NewUser("owner.only@x.com", employee.Id, active.Id, passwordHash: HiddenHash);
            var external = TestSupport.NewUser("ext.only@x.com", employee.Id, active.Id, external: true, passwordHash: HiddenHash);
            var samOne = TestSupport.NewUser("sam.one@x.com", employee.Id, active.Id);
            var samTwo = TestSupport.NewUser("sam.two@x.com", employee.Id, active.Id);
            samOne.FirstName = "sam";
            samTwo.FirstName = "sam";
            db.Users.AddRange(admin, owner, external, samOne, samTwo);
            await db.SaveChangesAsync();

            var adminProject = Project("Admin Project", "PRJ-ADMIN1", admin.Id, 11, 22);
            var ownerProject = Project("Owner Project", "PRJ-OWNER1", owner.Id, 12, 23);
            var externalProject = Project("External Project", "PRJ-EXT1", external.Id, 13, 24);
            db.Projects.AddRange(adminProject, ownerProject, externalProject);
            await db.SaveChangesAsync();

            db.Tasks.AddRange(
                TaskItem("Admin task", "TSK-ADMIN", adminProject.Id, admin.Id),
                TaskItem("Owner task", "TSK-OWNER", ownerProject.Id, owner.Id),
                TaskItem("External task", "TSK-EXT", externalProject.Id, external.Id));
            db.TaskLists.AddRange(
                new TaskList { Name = "Admin list", ProjectId = adminProject.Id },
                new TaskList { Name = "Owner list", ProjectId = ownerProject.Id },
                new TaskList { Name = "External list", ProjectId = externalProject.Id });
            db.Issues.AddRange(
                Issue("Admin issue", "ISS-ADMIN", adminProject.Id, admin.Id),
                Issue("Owner issue", "ISS-OWNER", ownerProject.Id, owner.Id),
                Issue("External issue", "ISS-EXT", externalProject.Id, external.Id));
            db.Milestones.AddRange(
                Milestone("Admin milestone", "MLS-ADMIN", adminProject.Id, admin.Id),
                Milestone("Owner milestone", "MLS-OWNER", ownerProject.Id, owner.Id),
                Milestone("External milestone", "MLS-EXT", externalProject.Id, external.Id));
            db.Timelogs.AddRange(
                Log("Admin log", "LOG-ADMIN", admin.Id, adminProject.Id),
                Log("Owner log", "LOG-OWNER", owner.Id, ownerProject.Id),
                Log("External log", "LOG-EXT", external.Id, externalProject.Id));
            await db.SaveChangesAsync();

            return new World
            {
                Db = db,
                Admin = admin,
                Owner = owner,
                External = external,
                AdminProject = adminProject,
                OwnerProject = ownerProject,
                ExternalProject = externalProject,
            };
        }

        public async Task<AssistantToolResult> Run(User user, string tool, string? json = null)
        {
            var registry = await ToolsFor(user);
            return await registry.ExecuteAsync(tool, json ?? "{}");
        }

        public async Task<AssistantToolRegistry> ToolsFor(User user)
        {
            var scope = new AccessScope(Db);
            await scope.LoadAsync(user.Id);
            var config = new ConfigurationBuilder().Build();
            var chat = new NullChatAccessSync();
            var users = new UserService(NullLogger<UserService>.Instance, Db, config, chat);
            IAssistantTool[] tools =
            [
                new MyDetailsTool(scope, users),
                new MyPermissionsTool(scope, users),
                new ProjectsTool(scope, users, new ProjectService(NullLogger<ProjectService>.Instance, Db, scope, chat)),
                new TasksTool(scope, users, new TaskService(NullLogger<TaskService>.Instance, Db, scope)),
                new TaskListsTool(scope, users, new TaskListService(NullLogger<TaskListService>.Instance, Db, scope)),
                new IssuesTool(scope, users, new IssueService(NullLogger<IssueService>.Instance, Db, scope)),
                new MilestonesTool(scope, users, new MilestoneService(NullLogger<MilestoneService>.Instance, Db, scope)),
                new TimeLogsTool(scope, users, new TimeLogService(NullLogger<TimeLogService>.Instance, Db, scope)),
                new RequestFormTool(),
            ];
            return new AssistantToolRegistry(tools);
        }

        public void Dispose() => Db.Dispose();

        private static Project Project(string name, string publicId, int ownerId, int statusId, int priorityId)
        {
            var project = TestSupport.NewProject(name, ownerId);
            project.PublicId = publicId;
            project.ProjectIdSync = HiddenSync + publicId;
            project.Description = HiddenDescription;
            project.StatusId = statusId;
            project.PriorityId = priorityId;
            return project;
        }

        private static PMS.Domain.Entities.Task TaskItem(string name, string publicId, int projectId, int userId) => new()
        {
            PublicId = publicId,
            TaskName = name,
            ProjectId = projectId,
            AssigneeId = userId,
            OwnerId = userId,
            StatusId = 16,
            PriorityId = 22,
            Description = HiddenDescription,
        };

        private static Issue Issue(string name, string publicId, int projectId, int userId) => new()
        {
            PublicId = publicId,
            BugName = name,
            ProjectId = projectId,
            AssigneeId = userId,
            ReporterId = userId,
            StatusId = 1,
            PriorityId = 2,
            Description = HiddenDescription,
        };

        private static Milestone Milestone(string name, string publicId, int projectId, int userId) => new()
        {
            PublicId = publicId,
            MilestoneName = name,
            ProjectId = projectId,
            OwnerId = userId,
            StatusId = 3,
            PriorityId = 4,
            Description = HiddenDescription,
        };

        private static TimeLog Log(string name, string publicId, int userId, int projectId) => new()
        {
            PublicId = publicId,
            LogTitle = name,
            UserId = userId,
            CreatedById = userId,
            ProjectId = projectId,
            Date = DateTime.UtcNow,
            DailyLogHours = 1.5m,
            Notes = HiddenDescription,
        };
    }
}
