using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PMS.Application.Common;
using PMS.Application.Common.Interfaces;
using PMS.Application.DTOs.Responses;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;

namespace PMS.Application.Services.Implementations;

public class DashboardService : BaseService<DashboardService>, IDashboardService
{
    private readonly IApplicationDbContext _context;
    private readonly IAccessScope _scope;

    public DashboardService(ILogger<DashboardService> logger, IApplicationDbContext context, IAccessScope scope) : base(logger)
    {
        _context = context;
        _scope = scope;
    }

    public async Task<DashboardSummaryResponse> GetSummaryAsync(CancellationToken cancellationToken = default)
    {
        return await ExecuteAsync(async () =>
        {
            var projects = _context.Projects.ScopeProjects(_scope);
            var tasks = _context.Tasks.ScopeTasks(_scope);
            var issues = _context.Issues.ScopeIssues(_scope);

            var projectStatus = await CountByAsync(projects.Select(p => p.StatusMaster != null ? p.StatusMaster.Value : null), cancellationToken);
            var taskStatus = await CountByAsync(tasks.Select(t => t.StatusMaster != null ? t.StatusMaster.Value : null), cancellationToken);
            var issueStatus = await CountByAsync(issues.Select(i => i.StatusMaster != null ? i.StatusMaster.Value : null), cancellationToken);

            var openIssues = issues.Where(i => i.StatusMaster == null
                || !AppConstants.DashboardClosedIssueStatuses.Contains(i.StatusMaster.Value));
            var severity = await CountByAsync(openIssues.Select(i => i.SeverityMaster != null ? i.SeverityMaster.Value : null), cancellationToken);

            var hours = await _context.Timelogs.ScopeTimeLogs(_scope).SumAsync(t => (decimal?)t.DailyLogHours, cancellationToken) ?? 0m;

            int Sum(IEnumerable<DashboardCount> rows, string[] names) =>
                rows.Where(r => names.Contains(r.Name, StringComparer.OrdinalIgnoreCase)).Sum(r => r.Count);

            var totalProjects = projectStatus.Sum(r => r.Count);
            var inactiveProjects = Sum(projectStatus, AppConstants.DashboardInactiveProjectStatuses);
            var totalTasks = taskStatus.Sum(r => r.Count);
            var completedTasks = Sum(taskStatus, [AppConstants.DashboardTaskStatusCompleted]);
            var cancelledTasks = Sum(taskStatus, [AppConstants.DashboardTaskStatusCancelled]);
            var totalIssues = issueStatus.Sum(r => r.Count);
            var openIssueCount = totalIssues - Sum(issueStatus, AppConstants.DashboardClosedIssueStatuses);
            // Cancelled tasks are not work left to do, so they do not count against the completion rate.
            var countable = totalTasks - cancelledTasks;
            var completionRate = countable > 0 ? (int)Math.Round(completedTasks * 100.0 / countable) : 0;

            var activeProjects = projects.Where(p => p.StatusMaster == null
                || !AppConstants.DashboardInactiveProjectStatuses.Contains(p.StatusMaster.Value));
            var progress = await tasks
                .Where(t => t.ProjectId != null && activeProjects.Any(p => p.Id == t.ProjectId))
                .GroupBy(t => t.ProjectId!.Value)
                .Select(g => new
                {
                    ProjectId = g.Key,
                    Total = g.Count(),
                    Completed = g.Count(t => t.StatusMaster != null && t.StatusMaster.Value == AppConstants.DashboardTaskStatusCompleted),
                })
                .OrderByDescending(x => x.Total)
                .Take(AppConstants.DashboardProjectProgressLimit)
                .ToListAsync(cancellationToken);
            var ids = progress.Select(p => p.ProjectId).ToList();
            var names = await _context.Projects.Where(p => ids.Contains(p.Id))
                .Select(p => new { p.Id, p.ProjectName }).ToDictionaryAsync(p => p.Id, p => p.ProjectName, cancellationToken);

            return new DashboardSummaryResponse(
                totalProjects,
                totalProjects - inactiveProjects,
                totalTasks,
                completedTasks,
                cancelledTasks,
                completionRate,
                totalIssues,
                openIssueCount,
                Math.Round(hours, 1),
                taskStatus,
                projectStatus,
                severity,
                progress.Select(p => new DashboardProjectProgress(p.ProjectId, names.GetValueOrDefault(p.ProjectId) ?? "", p.Total, p.Completed)).ToList());
        }, nameof(GetSummaryAsync));
    }

    private static async Task<IReadOnlyList<DashboardCount>> CountByAsync(IQueryable<string?> names, CancellationToken cancellationToken)
    {
        var rows = await names.GroupBy(n => n).Select(g => new { Name = g.Key, Count = g.Count() }).ToListAsync(cancellationToken);
        return rows.Select(r => new DashboardCount(r.Name ?? AppConstants.DashboardNoStatusLabel, r.Count))
            .OrderByDescending(r => r.Count).ToList();
    }
}
