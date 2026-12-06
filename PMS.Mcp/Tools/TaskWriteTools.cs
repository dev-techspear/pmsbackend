using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;
using PMS.Application.DTOs.Requests;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;

namespace PMS.Mcp.Tools;

[McpServerToolType]
public sealed class TaskWriteTools
{
    private static readonly HashSet<string> Mutable = new(AppConstants.McpTaskMutableFields, StringComparer.Ordinal);
    private readonly McpRequestContext _ctx;
    private readonly ITaskService _tasks;
    private readonly IMcpWriteSafetyService _safety;

    public TaskWriteTools(McpRequestContext ctx, ITaskService tasks, IMcpWriteSafetyService safety)
    {
        _ctx = ctx;
        _tasks = tasks;
        _safety = safety;
    }

    [McpServerTool(Name = AppConstants.McpToolCreateTask, ReadOnly = false, Destructive = false, Idempotent = false),
        Description(AppConstants.McpToolCreateTaskDescription)]
    public async Task<string> CreateTask(
        string task_name,
        int? project_id = null,
        int? task_list_id = null,
        int? milestone_id = null,
        int? assignee_id = null,
        int? status_id = null,
        int? priority_id = null,
        string? description = null,
        string? tags = null,
        DateTime? start_date = null,
        DateTime? due_date = null,
        bool dryRun = false,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(task_name))
            return AppConstants.McpTaskNameRequiredMessage;
        return await WriteAsync(1, dryRun, idempotencyKey,
            AppConstants.McpDryRunPrefix + "create_task=" + task_name.Trim(),
            async () =>
            {
                _ctx.EnsurePermission(AppConstants.PermTaskCreate);
                var created = await _tasks.CreateTaskAsync(new CreateTaskRequest(
                    TaskName: task_name.Trim(),
                    ProjectId: project_id,
                    TaskListId: task_list_id,
                    MilestoneId: milestone_id,
                    AssigneeId: assignee_id,
                    StatusId: status_id,
                    PriorityId: priority_id,
                    Description: description,
                    Tags: tags,
                    StartDate: start_date,
                    DueDate: due_date), _ctx.UserId.ToString());
                return McpRequestContext.Json(created);
            }, cancellationToken);
    }

    [McpServerTool(Name = AppConstants.McpToolUpdateTask, ReadOnly = false, Destructive = false, Idempotent = true),
        Description(AppConstants.McpToolUpdateTaskDescription)]
    public async Task<string> UpdateTask(
        int task_id,
        string? fields_json = null,
        string? task_name = null,
        string? description = null,
        int? status_id = null,
        int? priority_id = null,
        int? assignee_id = null,
        int? task_list_id = null,
        int? milestone_id = null,
        DateTime? start_date = null,
        DateTime? due_date = null,
        string? tags = null,
        bool dryRun = false,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(fields_json))
        {
            using var doc = JsonDocument.Parse(fields_json);
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (!Mutable.Contains(prop.Name))
                    return AppConstants.McpUnknownFieldMessage + ": " + prop.Name;
            }
        }

        return await WriteAsync(1, dryRun, idempotencyKey,
            AppConstants.McpDryRunPrefix + "update_task=" + task_id,
            async () =>
            {
                _ctx.EnsurePermission(AppConstants.PermTaskEdit);
                var updated = await _tasks.UpdateTaskAsync(task_id, new TaskUpdateRequest(
                    TaskName: task_name,
                    Description: description,
                    StatusId: status_id,
                    PriorityId: priority_id,
                    AssigneeId: assignee_id,
                    TaskListId: task_list_id,
                    MilestoneId: milestone_id,
                    StartDate: start_date,
                    DueDate: due_date,
                    Tags: tags), _ctx.UserId.ToString());
                return McpRequestContext.Json(updated);
            }, cancellationToken);
    }

    [McpServerTool(Name = AppConstants.McpToolChangeStatus, ReadOnly = false, Destructive = false, Idempotent = true),
        Description(AppConstants.McpToolChangeStatusDescription)]
    public Task<string> ChangeStatus(int task_id, int status_id, bool dryRun = false, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
        WriteAsync(1, dryRun, idempotencyKey, AppConstants.McpDryRunPrefix + "change_status=" + task_id,
            async () =>
            {
                _ctx.EnsurePermission(AppConstants.PermTaskEdit);
                return McpRequestContext.Json(await _tasks.UpdateTaskAsync(task_id, new TaskUpdateRequest(StatusId: status_id), _ctx.UserId.ToString()));
            },
            cancellationToken);

    [McpServerTool(Name = AppConstants.McpToolAssign, ReadOnly = false, Destructive = false, Idempotent = true),
        Description(AppConstants.McpToolAssignDescription)]
    public Task<string> Assign(int task_id, int assignee_id, bool dryRun = false, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
        WriteAsync(1, dryRun, idempotencyKey, AppConstants.McpDryRunPrefix + "assign=" + task_id,
            async () =>
            {
                _ctx.EnsurePermission(AppConstants.PermTaskEdit);
                return McpRequestContext.Json(await _tasks.UpdateTaskAsync(task_id, new TaskUpdateRequest(AssigneeId: assignee_id, AssigneeIds: [assignee_id]), _ctx.UserId.ToString()));
            },
            cancellationToken);

    [McpServerTool(Name = AppConstants.McpToolSetDates, ReadOnly = false, Destructive = false, Idempotent = true),
        Description(AppConstants.McpToolSetDatesDescription)]
    public Task<string> SetDates(int task_id, DateTime? start_date = null, DateTime? due_date = null, bool dryRun = false, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
        WriteAsync(1, dryRun, idempotencyKey, AppConstants.McpDryRunPrefix + "set_dates=" + task_id,
            async () =>
            {
                _ctx.EnsurePermission(AppConstants.PermTaskEdit);
                return McpRequestContext.Json(await _tasks.UpdateTaskAsync(task_id, new TaskUpdateRequest(StartDate: start_date, DueDate: due_date), _ctx.UserId.ToString()));
            },
            cancellationToken);

    [McpServerTool(Name = AppConstants.McpToolSetPriority, ReadOnly = false, Destructive = false, Idempotent = true),
        Description(AppConstants.McpToolSetPriorityDescription)]
    public Task<string> SetPriority(int task_id, int priority_id, bool dryRun = false, string? idempotencyKey = null, CancellationToken cancellationToken = default) =>
        WriteAsync(1, dryRun, idempotencyKey, AppConstants.McpDryRunPrefix + "set_priority=" + task_id,
            async () =>
            {
                _ctx.EnsurePermission(AppConstants.PermTaskEdit);
                return McpRequestContext.Json(await _tasks.UpdateTaskAsync(task_id, new TaskUpdateRequest(PriorityId: priority_id), _ctx.UserId.ToString()));
            },
            cancellationToken);

    [McpServerTool(Name = AppConstants.McpToolAddComment, ReadOnly = false, Destructive = false, Idempotent = false),
        Description(AppConstants.McpToolAddCommentDescription)]
    public async Task<string> AddComment(int task_id, string body, bool dryRun = false, string? idempotencyKey = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(body))
            return AppConstants.McpCommentRequiredMessage;
        return await WriteAsync(1, dryRun, idempotencyKey, AppConstants.McpDryRunPrefix + "add_comment=" + task_id, async () =>
        {
            _ctx.EnsurePermission(AppConstants.PermTaskEdit);
            var existing = await _tasks.GetTaskByIdAsync(task_id)
                ?? throw new InvalidOperationException(AppConstants.McpTokenNotFoundMessage);
            var stamp = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm") + " UTC";
            var block = (existing.Description ?? string.Empty).TrimEnd()
                + "\n\n[comment " + stamp + " by " + _ctx.UserId + "]\n"
                + body.Trim();
            var updated = await _tasks.UpdateTaskAsync(task_id, new TaskUpdateRequest(Description: block), _ctx.UserId.ToString());
            return McpRequestContext.Json(updated);
        }, cancellationToken);
    }

    [McpServerTool(Name = AppConstants.McpToolBulkCreateTasks, ReadOnly = false, Destructive = false, Idempotent = false),
        Description(AppConstants.McpToolBulkCreateTasksDescription)]
    public async Task<string> BulkCreateTasks(
        string tasks_json,
        int? project_id = null,
        int? task_list_id = null,
        bool dryRun = false,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default)
    {
        JsonElement[] items;
        try
        {
            using var doc = JsonDocument.Parse(tasks_json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return AppConstants.McpBulkJsonInvalidMessage;
            items = doc.RootElement.EnumerateArray().ToArray();
        }
        catch (JsonException)
        {
            return AppConstants.McpBulkJsonInvalidMessage;
        }

        if (items.Length < 1 || items.Length > AppConstants.McpMaxItemsPerCall)
            return AppConstants.McpMaxItemsRefusedMessage;

        foreach (var item in items)
        {
            foreach (var prop in item.EnumerateObject())
            {
                if (!Mutable.Contains(prop.Name) && prop.Name != "task_name")
                    return AppConstants.McpUnknownFieldMessage + ": " + prop.Name;
            }
            if (!item.TryGetProperty("task_name", out var nameEl) || nameEl.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(nameEl.GetString()))
                return AppConstants.McpBulkJsonInvalidMessage;
        }

        return await WriteAsync(items.Length, dryRun, idempotencyKey,
            AppConstants.McpDryRunPrefix + "bulk_create_tasks=" + items.Length,
            async () =>
            {
                _ctx.EnsurePermission(AppConstants.PermTaskCreate);
                var created = new List<object>();
                foreach (var item in items)
                {
                    var name = item.GetProperty("task_name").GetString()!.Trim();
                    var description = item.TryGetProperty("description", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
                    var row = await _tasks.CreateTaskAsync(new CreateTaskRequest(
                        TaskName: name,
                        ProjectId: project_id,
                        TaskListId: task_list_id,
                        Description: description), _ctx.UserId.ToString());
                    created.Add(row);
                }
                return McpRequestContext.Json(created);
            }, cancellationToken);
    }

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
            await _safety.CompleteAsync(_ctx.TokenId, items, idempotencyKey, payload.Length > AppConstants.McpIdempotencyResultMaxLength
                ? payload[..AppConstants.McpIdempotencyResultMaxLength]
                : payload, cancellationToken);
            return payload;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }
}
