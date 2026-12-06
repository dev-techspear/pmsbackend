using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using PMS.Application.Common;
using PMS.Application.Services.Implementations;
using PMS.Domain.Constants;
using PMS.Domain.Entities;
using Task = System.Threading.Tasks.Task;

namespace PMS.Tests;

/// <summary>
/// The home dashboard used to count the first 200 tasks/projects/issues in the browser and showed 0 hours, because
/// /reports/summary did not exist. These tests pin the server-side counts over the whole population.
/// </summary>
public class DashboardSummaryTests
{
    [Fact]
    public async Task Counts_cover_every_row_not_a_first_page_and_apply_the_status_rules()
    {
        using var db = TestSupport.NewContext();
        await PMS.Infrastructure.Data.DbInitializer.SeedAsync(db);
        var (admin, _, _, active, _) = await TestSupport.SeedRolesAsync(db);
        var boss = TestSupport.NewUser("boss@dash.test", admin.Id, active.Id);
        db.Users.Add(boss);
        await db.SaveChangesAsync();

        int Lookup(string category, string value) => db.MasterLookups.Single(m => m.Category == category && m.Value == value).Id;

        var live = TestSupport.NewProject("Live", boss.Id);
        live.StatusId = Lookup("ProjectStatus", "Active");
        var held = TestSupport.NewProject("Held", boss.Id);
        held.StatusId = Lookup("ProjectStatus", "On Hold");
        var done = TestSupport.NewProject("Done", boss.Id);
        done.StatusId = Lookup("ProjectStatus", "Completed");
        db.Projects.AddRange(live, held, done);
        await db.SaveChangesAsync();

        // 260 tasks: more than the old 200-row page.
        var completed = Lookup("TaskStatus", "Completed");
        var cancelled = Lookup("TaskStatus", "Cancelled");
        var open = Lookup("TaskStatus", "Open");
        for (var i = 0; i < 260; i++)
        {
            var t = TestSupport.NewTask("t" + i, i < 250 ? live.Id : done.Id);
            t.StatusId = i < 120 ? completed : i < 140 ? cancelled : open;
            db.Tasks.Add(t);
        }

        // Issues: 3 open (one Blocker, which the old chart folded into Medium) and 2 closed by different statuses.
        Issue NewIssue(string status, string severity) => new()
        {
            PublicId = "ISS-" + Guid.NewGuid().ToString("N")[..8], BugName = "i", ProjectId = live.Id,
            StatusId = Lookup("IssueStatus", status), SeverityId = Lookup("IssueSeverity", severity),
        };
        db.Issues.AddRange(NewIssue("Open", "Blocker"), NewIssue("Re-Open", "High"), NewIssue("In Progress", "High"),
            NewIssue("Not a defect", "Low"), NewIssue("Closed", "Critical"));
        db.Timelogs.AddRange(new TimeLog { UserId = boss.Id, ProjectId = live.Id, DailyLogHours = 7.5m },
            new TimeLog { UserId = boss.Id, ProjectId = live.Id, DailyLogHours = 2.25m });
        await db.SaveChangesAsync();

        var scope = new AccessScope(db);
        await scope.LoadAsync(boss.Id);
        var summary = await new DashboardService(NullLogger<DashboardService>.Instance, db, scope).GetSummaryAsync();

        Assert.Equal(3, summary.TotalProjects);
        Assert.Equal(1, summary.ActiveProjects); // On Hold and Completed are not active
        Assert.Equal(260, summary.TotalTasks);
        Assert.Equal(120, summary.CompletedTasks);
        Assert.Equal(20, summary.CancelledTasks);
        Assert.Equal((int)Math.Round(120 * 100.0 / 240), summary.CompletionRate); // cancelled tasks left out
        Assert.Equal(5, summary.TotalIssues);
        Assert.Equal(3, summary.OpenIssues);
        Assert.Equal(9.8m, summary.TotalHoursLogged);
        Assert.Equal(new Dictionary<string, int> { ["Completed"] = 120, ["Cancelled"] = 20, ["Open"] = 120 },
            summary.TaskStatusCounts.ToDictionary(c => c.Name, c => c.Count));
        Assert.Equal(new Dictionary<string, int> { ["Blocker"] = 1, ["High"] = 2 },
            summary.OpenIssueSeverityCounts.ToDictionary(c => c.Name, c => c.Count));
        var progress = Assert.Single(summary.ProjectTaskProgress); // only the active project
        Assert.Equal((live.Id, 250, 120), (progress.ProjectId, progress.Total, progress.Completed));
    }

    [Fact]
    public async Task A_freelancer_sees_counts_for_their_own_projects_only()
    {
        using var db = TestSupport.NewContext();
        var (_, employee, freelancer, active, _) = await TestSupport.SeedRolesAsync(db);
        var boss = TestSupport.NewUser("boss2@dash.test", employee.Id, active.Id);
        var free = TestSupport.NewUser("free@dash.test", freelancer.Id, active.Id, external: true);
        db.Users.AddRange(boss, free);
        await db.SaveChangesAsync();
        var mine = TestSupport.NewProject("Mine", boss.Id);
        mine.TeamMembers.Add(new ProjectMember { UserId = free.Id });
        var other = TestSupport.NewProject("Other", boss.Id);
        db.Projects.AddRange(mine, other);
        await db.SaveChangesAsync();
        db.Tasks.AddRange(TestSupport.NewTask("a", mine.Id), TestSupport.NewTask("b", other.Id), TestSupport.NewTask("c", other.Id));
        await db.SaveChangesAsync();

        var scope = new AccessScope(db);
        await scope.LoadAsync(free.Id);
        var summary = await new DashboardService(NullLogger<DashboardService>.Instance, db, scope).GetSummaryAsync();

        Assert.Equal(1, summary.TotalProjects);
        Assert.Equal(1, summary.TotalTasks);
    }
}
