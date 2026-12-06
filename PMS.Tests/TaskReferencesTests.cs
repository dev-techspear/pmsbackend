using Microsoft.Extensions.Logging.Abstractions;
using PMS.Application.Common;
using PMS.Application.DTOs.Requests;
using PMS.Application.DTOs.Responses;
using PMS.Application.Services.Implementations;
using PMS.Domain.Entities;
using Task = System.Threading.Tasks.Task;

namespace PMS.Tests;

/// <summary>
/// A task used to come back with only ids, so every dropdown on the edit screen printed "3" instead of
/// the project name and the task list showed no project. The response now names its project, task list,
/// milestone and team, in the shapes the screens read.
/// </summary>
public class TaskReferencesTests
{
    private static async Task<(TaskService svc, User admin, Project project, TaskList list, Milestone milestone)> BuildAsync()
    {
        var db = TestSupport.NewContext();
        var (adminRole, _, _, active, _) = await TestSupport.SeedRolesAsync(db);
        var admin = TestSupport.NewUser("admin@x.com", adminRole.Id, active.Id);
        db.Users.Add(admin);
        var project = TestSupport.NewProject("Payments");
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        var list = new TaskList { ProjectId = project.Id, Name = "Phase 1" };
        var milestone = new Milestone { PublicId = "MLS-1", MilestoneName = "Go live", ProjectId = project.Id };
        db.TaskLists.Add(list);
        db.Milestones.Add(milestone);
        await db.SaveChangesAsync();
        var scope = new AccessScope(db);
        await scope.LoadAsync(admin.Id);
        return (new TaskService(NullLogger<TaskService>.Instance, db, scope), admin, project, list, milestone);
    }

    [Fact]
    public async Task A_task_names_its_project_task_list_and_milestone_on_create_get_and_list()
    {
        var (svc, admin, project, list, milestone) = await BuildAsync();
        var created = await svc.CreateTaskAsync(
            new CreateTaskRequest("T", ProjectId: project.Id, TaskListId: list.Id, MilestoneId: milestone.Id), admin.Id.ToString());

        void Check(TaskResponse? t)
        {
            Assert.NotNull(t);
            Assert.Equal((project.Id, "Payments"), (t!.Project!.Id, t.Project.ProjectName));
            Assert.Equal((list.Id, "Phase 1"), (t.TaskList!.Id, t.TaskList.Name));
            Assert.Equal((milestone.Id, "Go live"), (t.Milestone!.Id, t.Milestone.MilestoneName));
        }
        Check(created);
        Check(await svc.GetTaskByIdAsync(created.Id));
        Check((await svc.GetTasksAsync(0, 10, project.Id, null, null, null)).Items.Single());
        Check((await svc.SearchTasksAsync("T", 10)).Single());
    }

    [Fact]
    public async Task A_task_with_no_task_list_or_milestone_has_null_references_not_an_error()
    {
        var (svc, admin, project, _, _) = await BuildAsync();
        var created = await svc.CreateTaskAsync(new CreateTaskRequest("Bare", ProjectId: project.Id), admin.Id.ToString());
        Assert.Equal("Payments", created.Project!.ProjectName);
        Assert.Null(created.TaskList);
        Assert.Null(created.Milestone);
        Assert.Null(created.AssociatedTeam);
    }

    [Fact]
    public async Task The_references_serialise_in_the_snake_case_names_the_screens_read()
    {
        var (svc, admin, project, list, milestone) = await BuildAsync();
        var created = await svc.CreateTaskAsync(
            new CreateTaskRequest("T", ProjectId: project.Id, TaskListId: list.Id, MilestoneId: milestone.Id), admin.Id.ToString());
        var json = System.Text.Json.JsonSerializer.Serialize(created,
            new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.SnakeCaseLower });
        Assert.Contains("\"project\":{\"id\":" + project.Id + ",\"project_name\":\"Payments\"}", json);
        Assert.Contains("\"task_list\":{\"id\":" + list.Id + ",\"name\":\"Phase 1\"}", json);
        Assert.Contains("\"milestone\":{\"id\":" + milestone.Id + ",\"milestone_name\":\"Go live\"}", json);
    }
}
