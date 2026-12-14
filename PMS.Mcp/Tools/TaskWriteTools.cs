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
    private readonly Microsoft.Extensions.Logging.ILogger<TaskWriteTools> _logger;

    public TaskWriteTools(McpRequestContext ctx, ITaskService tasks, IMcpWriteSafetyService safety, Microsoft.Extensions.Logging.ILogger<TaskWriteTools> logger)
    {
        _ctx = ctx;
        _tasks = tasks;
        _safety = safety;
        _logger = logger;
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
        decimal? estimated_hours = null,
        string? billing_type = null,
        bool dryRun = false,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(task_name))
            return AppConstants.McpTaskNameRequiredMessage;
        if (InvalidField(estimated_hours, billing_type) is { } invalid)
            return invalid;
        var request = new CreateTaskRequest(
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
            DueDate: due_date,
            EstimatedHours: estimated_hours,
            BillingType: billing_type ?? AppConstants.TaskBillingTypeBillable,
            AssigneeIds: OneAssignee(assignee_id));

        return await WriteAsync(1, dryRun, idempotencyKey,
            AppConstants.McpDryRunPrefix + "create_task=" + request.TaskName + " " + McpRequestContext.Json(request),
            async () =>
            {
                _ctx.EnsurePermission(AppConstants.PermTaskCreate);
                return McpRequestContext.Json(await _tasks.CreateTaskAsync(request, _ctx.UserId.ToString()));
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
        decimal? estimated_hours = null,
        string? billing_type = null,
        bool dryRun = false,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default)
    {
        JsonDocument? fieldsDoc = null;
        Dictionary<string, JsonElement> fields = new(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(fields_json))
        {
            try
            {
                fieldsDoc = JsonDocument.Parse(fields_json);
            }
            catch (JsonException)
            {
                return AppConstants.McpFieldsJsonInvalidMessage;
            }

            if (fieldsDoc.RootElement.ValueKind != JsonValueKind.Object)
            {
                fieldsDoc.Dispose();
                return AppConstants.McpFieldsJsonInvalidMessage;
            }

            foreach (var prop in fieldsDoc.RootElement.EnumerateObject())
            {
                if (!Mutable.Contains(prop.Name))
                {
                    var unknown = prop.Name;
                    fieldsDoc.Dispose();
                    return AppConstants.McpUnknownFieldMessage + ": " + unknown;
                }
                fields[prop.Name] = prop.Value;
            }
        }

        using var _ = fieldsDoc;
        TaskUpdateRequest request;
        try
        {
            // Named parameters win; fields_json fills the rest. Wrong types are refused, never silently dropped.
            request = new TaskUpdateRequest(
                TaskName: task_name ?? FieldString(fields, "task_name"),
                Description: description ?? FieldString(fields, "description"),
                StatusId: status_id ?? FieldInt(fields, "status_id"),
                PriorityId: priority_id ?? FieldInt(fields, "priority_id"),
                AssigneeId: assignee_id ?? FieldInt(fields, "assignee_id"),
                TaskListId: task_list_id ?? FieldInt(fields, "task_list_id"),
                MilestoneId: milestone_id ?? FieldInt(fields, "milestone_id"),
                StartDate: start_date ?? FieldDate(fields, "start_date"),
                DueDate: due_date ?? FieldDate(fields, "due_date"),
                Tags: tags ?? FieldString(fields, "tags"),
                EstimatedHours: estimated_hours ?? FieldDecimal(fields, "estimated_hours"),
                BillingType: billing_type ?? FieldString(fields, "billing_type"));
        }
        catch (InvalidOperationException ex)
        {
            return ex.Message;
        }
        if (InvalidField(request.EstimatedHours, request.BillingType) is { } invalid)
            return invalid;
        request = request with { AssigneeIds = OneAssignee(request.AssigneeId) };

        return await WriteAsync(1, dryRun, idempotencyKey,
            AppConstants.McpDryRunPrefix + "update_task=" + task_id + " " + McpRequestContext.Json(request),
            async () =>
            {
                _ctx.EnsurePermission(AppConstants.PermTaskEdit);
                var updated = await _tasks.UpdateTaskAsync(task_id, request, _ctx.UserId.ToString());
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
            // Clone: the elements must outlive the document, which is disposed when this block ends.
            items = doc.RootElement.EnumerateArray().Select(e => e.Clone()).ToArray();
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

        // Parse every item first: a wrong type anywhere refuses the whole call before a single task exists.
        List<CreateTaskRequest> requests;
        try
        {
            requests = items.Select(item => BuildCreate(item, project_id, task_list_id)).ToList();
        }
        catch (InvalidOperationException ex)
        {
            return ex.Message;
        }

        foreach (var request in requests)
        {
            if (InvalidField(request.EstimatedHours, request.BillingType) is { } invalid)
                return invalid;
        }

        return await WriteAsync(items.Length, dryRun, idempotencyKey,
            AppConstants.McpDryRunPrefix + "bulk_create_tasks=" + items.Length + " " + McpRequestContext.Json(requests),
            async () =>
            {
                _ctx.EnsurePermission(AppConstants.PermTaskCreate);
                var created = new List<object>();
                foreach (var request in requests)
                {
                    try
                    {
                        created.Add(await _tasks.CreateTaskAsync(request, _ctx.UserId.ToString()));
                    }
                    catch (Exception ex) when (created.Count > 0)
                    {
                        // Each task is saved on its own, so say exactly how far it got instead of hiding the tasks that exist.
                        throw new InvalidOperationException(string.Format(
                            AppConstants.McpBulkStoppedFormat, created.Count, requests.Count, McpRequestContext.SafeError(ex, _logger)));
                    }
                }
                return McpRequestContext.Json(created);
            }, cancellationToken);
    }

    private static CreateTaskRequest BuildCreate(JsonElement item, int? projectId, int? defaultTaskListId)
    {
        var fields = item.EnumerateObject().ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal);
        return new CreateTaskRequest(
            TaskName: FieldString(fields, "task_name")!.Trim(),
            ProjectId: projectId,
            TaskListId: FieldInt(fields, "task_list_id") ?? defaultTaskListId,
            MilestoneId: FieldInt(fields, "milestone_id"),
            AssigneeId: FieldInt(fields, "assignee_id"),
            StatusId: FieldInt(fields, "status_id"),
            PriorityId: FieldInt(fields, "priority_id"),
            Description: FieldString(fields, "description"),
            Tags: FieldString(fields, "tags"),
            StartDate: FieldDate(fields, "start_date"),
            DueDate: FieldDate(fields, "due_date"),
            EstimatedHours: FieldDecimal(fields, "estimated_hours"),
            BillingType: FieldString(fields, "billing_type") ?? AppConstants.TaskBillingTypeBillable,
            AssigneeIds: OneAssignee(FieldInt(fields, "assignee_id")));
    }

    /// <summary>The screens show the assignees list, so a single assignee_id has to fill it too (as the assign tool does).</summary>
    private static int[]? OneAssignee(int? assigneeId) => assigneeId is { } id ? [id] : null;

    private static string? InvalidField(decimal? estimatedHours, string? billingType)
    {
        if (estimatedHours is < 0 or > AppConstants.MaxEstimatedHours)
            return AppConstants.McpFieldInvalidMessage + ": estimated_hours";
        if (billingType != null && !AppConstants.TaskBillingTypes.Contains(billingType))
            return AppConstants.McpFieldInvalidMessage + ": billing_type";
        return null;
    }

    private static decimal? FieldDecimal(IReadOnlyDictionary<string, JsonElement> f, string name)
    {
        if (!f.TryGetValue(name, out var v) || v.ValueKind == JsonValueKind.Null) return null;
        if (v.ValueKind != JsonValueKind.Number || !v.TryGetDecimal(out var n))
            throw new InvalidOperationException(AppConstants.McpFieldInvalidMessage + ": " + name);
        return n;
    }

    private static string? FieldString(IReadOnlyDictionary<string, JsonElement> f, string name)
    {
        if (!f.TryGetValue(name, out var v) || v.ValueKind == JsonValueKind.Null) return null;
        if (v.ValueKind != JsonValueKind.String) throw new InvalidOperationException(AppConstants.McpFieldInvalidMessage + ": " + name);
        return v.GetString();
    }

    private static int? FieldInt(IReadOnlyDictionary<string, JsonElement> f, string name)
    {
        if (!f.TryGetValue(name, out var v) || v.ValueKind == JsonValueKind.Null) return null;
        if (v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out var n))
            throw new InvalidOperationException(AppConstants.McpFieldInvalidMessage + ": " + name);
        return n;
    }

    private static DateTime? FieldDate(IReadOnlyDictionary<string, JsonElement> f, string name)
    {
        if (!f.TryGetValue(name, out var v) || v.ValueKind == JsonValueKind.Null) return null;
        if (v.ValueKind != JsonValueKind.String || !v.TryGetDateTime(out var d))
            throw new InvalidOperationException(AppConstants.McpFieldInvalidMessage + ": " + name);
        return d;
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
            return McpRequestContext.SafeError(ex, _logger);
        }
    }
}
