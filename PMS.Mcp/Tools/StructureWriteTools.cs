using System.ComponentModel;
using ModelContextProtocol.Server;
using PMS.Application.DTOs.Requests;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;

namespace PMS.Mcp.Tools;

[McpServerToolType]
public sealed class StructureWriteTools
{
    private readonly McpRequestContext _ctx;
    private readonly IMilestoneService _milestones;
    private readonly ITaskListService _taskLists;
    private readonly ITaskService _tasks;
    private readonly IProjectService _projects;
    private readonly IMcpWriteSafetyService _safety;
    private readonly Microsoft.Extensions.Logging.ILogger<StructureWriteTools> _logger;

    public StructureWriteTools(
        McpRequestContext ctx,
        IMilestoneService milestones,
        ITaskListService taskLists,
        ITaskService tasks,
        IProjectService projects,
        IMcpWriteSafetyService safety,
        Microsoft.Extensions.Logging.ILogger<StructureWriteTools> logger)
    {
        _ctx = ctx;
        _milestones = milestones;
        _taskLists = taskLists;
        _tasks = tasks;
        _projects = projects;
        _safety = safety;
        _logger = logger;
    }

    [McpServerTool(Name = AppConstants.McpToolCreateMilestone, ReadOnly = false, Destructive = false, Idempotent = false),
        Description(AppConstants.McpToolCreateMilestoneDescription)]
    public async Task<string> CreateMilestone(
        string milestone_name,
        int project_id,
        string? description = null,
        int? status_id = null,
        int? priority_id = null,
        DateTime? start_date = null,
        DateTime? end_date = null,
        bool dryRun = false,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(milestone_name))
            return AppConstants.McpMilestoneNameRequiredMessage;
        return await WriteAsync(1, dryRun, idempotencyKey, AppConstants.McpDryRunPrefix + "create_milestone", async () =>
        {
            _ctx.EnsurePermission(AppConstants.PermMilestoneCreate);
            var created = await _milestones.CreateMilestoneAsync(new CreateMilestoneRequest(
                MilestoneName: milestone_name.Trim(),
                ProjectId: project_id,
                Description: description,
                StatusId: status_id,
                PriorityId: priority_id,
                StartDate: start_date,
                EndDate: end_date), _ctx.UserId.ToString());
            return McpRequestContext.Json(created);
        }, cancellationToken);
    }

    [McpServerTool(Name = AppConstants.McpToolUpdateMilestone, ReadOnly = false, Destructive = false, Idempotent = true),
        Description(AppConstants.McpToolUpdateMilestoneDescription)]
    public Task<string> UpdateMilestone(
        int milestone_id,
        string? milestone_name = null,
        string? description = null,
        int? status_id = null,
        bool dryRun = false,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default) =>
        WriteAsync(1, dryRun, idempotencyKey, AppConstants.McpDryRunPrefix + "update_milestone=" + milestone_id, async () =>
        {
            _ctx.EnsurePermission(AppConstants.PermMilestoneEdit);
            var updated = await _milestones.UpdateMilestoneAsync(milestone_id, new MilestoneUpdateRequest(
                MilestoneName: milestone_name,
                Description: description,
                StatusId: status_id), _ctx.UserId.ToString());
            return McpRequestContext.Json(updated);
        }, cancellationToken);

    [McpServerTool(Name = AppConstants.McpToolCreateTaskList, ReadOnly = false, Destructive = false, Idempotent = false),
        Description(AppConstants.McpToolCreateTaskListDescription)]
    public async Task<string> CreateTaskList(
        string name,
        int project_id,
        int? milestone_id = null,
        string? description = null,
        bool dryRun = false,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name))
            return AppConstants.McpTaskListNameRequiredMessage;
        return await WriteAsync(1, dryRun, idempotencyKey, AppConstants.McpDryRunPrefix + "create_task_list", async () =>
        {
            _ctx.EnsurePermission(AppConstants.PermTaskListCreate);
            var created = await _taskLists.CreateTaskListAsync(
                new CreateTaskListRequest(project_id, name.Trim(), milestone_id, description),
                _ctx.UserId.ToString());
            return McpRequestContext.Json(created);
        }, cancellationToken);
    }

    [McpServerTool(Name = AppConstants.McpToolUpdateTaskList, ReadOnly = false, Destructive = false, Idempotent = true),
        Description(AppConstants.McpToolUpdateTaskListDescription)]
    public Task<string> UpdateTaskList(
        int task_list_id,
        string? name = null,
        int? milestone_id = null,
        string? description = null,
        bool dryRun = false,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default) =>
        WriteAsync(1, dryRun, idempotencyKey, AppConstants.McpDryRunPrefix + "update_task_list=" + task_list_id, async () =>
        {
            _ctx.EnsurePermission(AppConstants.PermTaskListEdit);
            var updated = await _taskLists.UpdateTaskListAsync(task_list_id, new TaskListUpdateRequest(name, milestone_id, description), _ctx.UserId.ToString());
            return McpRequestContext.Json(updated);
        }, cancellationToken);

    [McpServerTool(Name = AppConstants.McpToolPlaceTask, ReadOnly = false, Destructive = false, Idempotent = true),
        Description(AppConstants.McpToolPlaceTaskDescription)]
    public Task<string> PlaceTask(
        int task_id,
        int? milestone_id = null,
        int? task_list_id = null,
        bool dryRun = false,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default) =>
        WriteAsync(1, dryRun, idempotencyKey, AppConstants.McpDryRunPrefix + "place_task=" + task_id, async () =>
        {
            _ctx.EnsurePermission(AppConstants.PermTaskEdit);
            var updated = await _tasks.UpdateTaskAsync(task_id, new TaskUpdateRequest(
                MilestoneId: milestone_id,
                TaskListId: task_list_id), _ctx.UserId.ToString());
            return McpRequestContext.Json(updated);
        }, cancellationToken);

    [McpServerTool(Name = AppConstants.McpToolChangeProjectStatus, ReadOnly = false, Destructive = false, Idempotent = true),
        Description(AppConstants.McpToolChangeProjectStatusDescription)]
    public Task<string> ChangeProjectStatus(
        int project_id,
        int status_id,
        bool dryRun = false,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default) =>
        WriteAsync(1, dryRun, idempotencyKey, AppConstants.McpDryRunPrefix + "change_project_status=" + project_id + " status_id=" + status_id, async () =>
        {
            _ctx.EnsurePermission(AppConstants.PermProjectEdit);
            return McpRequestContext.Json(await _projects.ChangeProjectStatusAsync(project_id, status_id, _ctx.UserId.ToString()));
        }, cancellationToken);

    private async Task<string> WriteAsync(
        int items,
        bool dryRun,
        string? idempotencyKey,
        string preview,
        Func<Task<string>> action,
        CancellationToken cancellationToken)
    {
        await _ctx.EnsureScopeAsync(cancellationToken);
        var gate = await _safety.BeginAsync(_ctx.TokenId, items, dryRun, idempotencyKey, preview, cancellationToken);
        if (gate.Kind != McpWriteGateKind.Proceed)
            return gate.Message;
        try
        {
            var payload = await action();
            var store = payload.Length > AppConstants.McpIdempotencyResultMaxLength
                ? payload[..AppConstants.McpIdempotencyResultMaxLength]
                : payload;
            await _safety.CompleteAsync(_ctx.TokenId, items, idempotencyKey, store, cancellationToken);
            return payload;
        }
        catch (Exception ex)
        {
            return McpRequestContext.SafeError(ex, _logger);
        }
    }
}
