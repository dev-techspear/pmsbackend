using System.ComponentModel;
using ModelContextProtocol.Server;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;

namespace PMS.Mcp.Tools;

[McpServerToolType]
public sealed class ReadTools
{
    private readonly McpRequestContext _ctx;
    private readonly IUserService _users;
    private readonly IProjectService _projects;
    private readonly ITaskService _tasks;
    private readonly ITaskListService _taskLists;
    private readonly IIssueService _issues;
    private readonly IMilestoneService _milestones;
    private readonly ITimeLogService _timeLogs;
    private readonly IMasterService _masters;

    public ReadTools(
        McpRequestContext ctx,
        IUserService users,
        IProjectService projects,
        ITaskService tasks,
        ITaskListService taskLists,
        IIssueService issues,
        IMilestoneService milestones,
        ITimeLogService timeLogs,
        IMasterService masters)
    {
        _ctx = ctx;
        _users = users;
        _projects = projects;
        _tasks = tasks;
        _taskLists = taskLists;
        _issues = issues;
        _milestones = milestones;
        _timeLogs = timeLogs;
        _masters = masters;
    }

    [McpServerTool(ReadOnly = true, Destructive = false, Name = AppConstants.McpToolWhoami), Description(AppConstants.McpToolWhoamiDescription)]
    public async Task<string> Whoami(CancellationToken cancellationToken)
    {
        await _ctx.EnsureScopeAsync(cancellationToken);
        var me = await _users.GetUserByIdAsync(_ctx.UserId);
        return McpRequestContext.Json(me);
    }

    [McpServerTool(ReadOnly = true, Destructive = false, Name = AppConstants.McpToolProjects), Description(AppConstants.McpToolProjectsDescription)]
    public async Task<string> ListProjects(
        [Description("Page size")] int? pageSize,
        [Description("Search text")] string? search,
        [Description("Status id")] int? statusId,
        CancellationToken cancellationToken)
    {
        await _ctx.EnsureScopeAsync(cancellationToken);
        try
        {
            var size = _ctx.ResolvePageSize(pageSize);
            var result = await _projects.GetProjectsAsync(0, size, search, statusId, false);
            return McpRequestContext.Json(result);
        }
        catch (InvalidOperationException ex)
        {
            return ex.Message;
        }
    }

    [McpServerTool(ReadOnly = true, Destructive = false, Name = AppConstants.McpToolProjectGet), Description(AppConstants.McpToolProjectGetDescription)]
    public async Task<string> GetProject(int project_id, CancellationToken cancellationToken)
    {
        await _ctx.EnsureScopeAsync(cancellationToken);
        var result = await _projects.GetProjectByIdAsync(project_id);
        return McpRequestContext.Json(result);
    }

    [McpServerTool(ReadOnly = true, Destructive = false, Name = AppConstants.McpToolTasks), Description(AppConstants.McpToolTasksDescription)]
    public async Task<string> ListTasks(int? page_size, int? project_id, int? task_list_id, int? status_id, int? assignee_id, string? search, CancellationToken cancellationToken)
    {
        await _ctx.EnsureScopeAsync(cancellationToken);
        var size = _ctx.ResolvePageSize(page_size);
        var result = await _tasks.GetTasksAsync(0, size, project_id, task_list_id, status_id, assignee_id, search: search);
        return McpRequestContext.Json(result);
    }

    [McpServerTool(ReadOnly = true, Destructive = false, Name = AppConstants.McpToolTaskGet), Description(AppConstants.McpToolTaskGetDescription)]
    public async Task<string> GetTask(int task_id, CancellationToken cancellationToken)
    {
        await _ctx.EnsureScopeAsync(cancellationToken);
        var result = await _tasks.GetTaskByIdAsync(task_id);
        return McpRequestContext.Json(result);
    }

    [McpServerTool(ReadOnly = true, Destructive = false, Name = AppConstants.McpToolTaskLists), Description(AppConstants.McpToolTaskListsDescription)]
    public async Task<string> ListTaskLists(int? project_id, string? search, CancellationToken cancellationToken)
    {
        await _ctx.EnsureScopeAsync(cancellationToken);
        var result = await _taskLists.GetTaskListsAsync(project_id, search);
        return McpRequestContext.Json(result);
    }

    [McpServerTool(ReadOnly = true, Destructive = false, Name = AppConstants.McpToolMilestones), Description(AppConstants.McpToolMilestonesDescription)]
    public async Task<string> ListMilestones(int? page_size, int? project_id, int? status_id, string? search, CancellationToken cancellationToken)
    {
        await _ctx.EnsureScopeAsync(cancellationToken);
        var size = _ctx.ResolvePageSize(page_size);
        var result = await _milestones.GetMilestonesAsync(0, size, project_id, status_id, search);
        return McpRequestContext.Json(result);
    }

    [McpServerTool(ReadOnly = true, Destructive = false, Name = AppConstants.McpToolIssues), Description(AppConstants.McpToolIssuesDescription)]
    public async Task<string> ListIssues(int? page_size, int? project_id, int? status_id, int? assignee_id, string? search, CancellationToken cancellationToken)
    {
        await _ctx.EnsureScopeAsync(cancellationToken);
        var size = _ctx.ResolvePageSize(page_size);
        var result = await _issues.GetIssuesAsync(0, size, project_id, status_id, assignee_id, null, search);
        return McpRequestContext.Json(result);
    }

    [McpServerTool(ReadOnly = true, Destructive = false, Name = AppConstants.McpToolTimeLogs), Description(AppConstants.McpToolTimeLogsDescription)]
    public async Task<string> ListTimeLogs(int? page_size, int? project_id, int? task_id, int? user_id, CancellationToken cancellationToken)
    {
        await _ctx.EnsureScopeAsync(cancellationToken);
        var size = _ctx.ResolvePageSize(page_size);
        var result = await _timeLogs.GetTimeLogsAsync(0, size, project_id, task_id, user_id, null);
        return McpRequestContext.Json(result);
    }

    [McpServerTool(ReadOnly = true, Destructive = false, Name = AppConstants.McpToolUsers), Description(AppConstants.McpToolUsersDescription)]
    public async Task<string> ListUsers(int? page_size, string? search, CancellationToken cancellationToken)
    {
        await _ctx.EnsureScopeAsync(cancellationToken);
        var size = _ctx.ResolvePageSize(page_size);
        var result = await _users.GetUsersAsync(0, size, search, null, true);
        return McpRequestContext.Json(result);
    }

    [McpServerTool(ReadOnly = true, Destructive = false, Name = AppConstants.McpToolLookups), Description(AppConstants.McpToolLookupsDescription)]
    public async Task<string> Lookups(CancellationToken cancellationToken)
    {
        await _ctx.EnsureScopeAsync(cancellationToken);
        var statuses = await _masters.GetStatusesAsync();
        var priorities = await _masters.GetPrioritiesAsync();
        return McpRequestContext.Json(new { statuses, priorities });
    }

    [McpServerTool(ReadOnly = true, Destructive = false, Name = AppConstants.McpToolMyWork), Description(AppConstants.McpToolMyWorkDescription)]
    public async Task<string> MyWork(int? page_size, CancellationToken cancellationToken)
    {
        await _ctx.EnsureScopeAsync(cancellationToken);
        var size = _ctx.ResolvePageSize(page_size);
        var tasks = await _tasks.GetTasksAsync(0, size, null, null, null, _ctx.UserId);
        return McpRequestContext.Json(tasks);
    }

    [McpServerTool(ReadOnly = true, Destructive = false, Name = AppConstants.McpToolProjectSummary), Description(AppConstants.McpToolProjectSummaryDescription)]
    public async Task<string> ProjectSummary(int project_id, CancellationToken cancellationToken)
    {
        await _ctx.EnsureScopeAsync(cancellationToken);
        var project = await _projects.GetProjectByIdAsync(project_id);
        var tasks = await _tasks.GetTasksAsync(0, AppConstants.McpDefaultPageSize, project_id, null, null, null);
        var milestones = await _milestones.GetMilestonesAsync(0, AppConstants.McpDefaultPageSize, project_id, null, null);
        return McpRequestContext.Json(new { project, tasks, milestones });
    }
}
