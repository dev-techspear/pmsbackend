using Microsoft.Extensions.Logging.Abstractions;
using PMS.Application.Common;
using PMS.Application.Common.Interfaces;
using PMS.Application.Services.Implementations;
using PMS.Domain.Constants;
using PMS.Infrastructure.Data;
using Task = System.Threading.Tasks.Task;

namespace PMS.Tests;

/// <summary>The dashboard timeline: one row per project with the task date range, client projects filterable.</summary>
public class ProjectTimelineTests
{
    private static async Task<(ProjectService svc, ApplicationDbContext db)> NewServiceAsync()
    {
        var db = TestSupport.NewContext();
        var (admin, _, _, active, _) = await TestSupport.SeedRolesAsync(db);
        var u = TestSupport.NewUser("a@x.com", admin.Id, active.Id);
        db.Users.Add(u); await db.SaveChangesAsync();
        var scope = new AccessScope(db);
        await scope.LoadAsync(u.Id);
        return (new ProjectService(NullLogger<ProjectService>.Instance, db, scope, new NullChatAccessSync()), db);
    }

    [Fact]
    public async Task Task_dates_set_the_project_bar_and_the_internal_filter_leaves_client_projects_out()
    {
        var (svc, db) = await NewServiceAsync();
        using var _ = db;
        var inside = TestSupport.NewProject("Inside"); inside.ProjectType = AppConstants.ProjectTypeInternal;
        var client = TestSupport.NewProject("Client"); client.ProjectType = AppConstants.ProjectTypeExternal;
        db.Projects.AddRange(inside, client); await db.SaveChangesAsync();

        var t1 = TestSupport.NewTask("a", inside.Id); t1.StartDate = new DateTime(2027, 1, 5); t1.DueDate = new DateTime(2027, 1, 20);
        var t2 = TestSupport.NewTask("b", inside.Id); t2.StartDate = new DateTime(2027, 2, 1); t2.DueDate = new DateTime(2027, 3, 10); t2.CompletionPercentage = 100;
        db.Tasks.AddRange(t1, t2); await db.SaveChangesAsync();

        var internalOnly = (await svc.GetTimelineAsync(AppConstants.ProjectTypeInternal)).ToList();
        Assert.Equal(["Inside"], internalOnly.Select(p => p.ProjectName).ToArray());
        var bar = internalOnly[0];
        Assert.Equal(new DateTime(2027, 1, 5), bar.StartDate);
        Assert.Equal(new DateTime(2027, 3, 10), bar.EndDate);
        Assert.Equal(2, bar.TaskCount);
        Assert.Equal(1, bar.CompletedTaskCount);

        var all = (await svc.GetTimelineAsync(null)).Select(p => p.ProjectName).OrderBy(n => n).ToArray();
        Assert.Equal(["Client", "Inside"], all);
    }

    [Fact]
    public async Task A_project_with_no_task_dates_falls_back_to_its_expected_dates()
    {
        var (svc, db) = await NewServiceAsync();
        using var _ = db;
        var p = TestSupport.NewProject("Planned");
        p.ExpectedStartDate = new DateTime(2027, 6, 1); p.ExpectedEndDate = new DateTime(2027, 9, 1);
        db.Projects.Add(p); await db.SaveChangesAsync();

        var bar = (await svc.GetTimelineAsync(null)).Single();
        Assert.Equal(new DateTime(2027, 6, 1), bar.StartDate);
        Assert.Equal(new DateTime(2027, 9, 1), bar.EndDate);
        Assert.Equal(0, bar.TaskCount);
    }
}
