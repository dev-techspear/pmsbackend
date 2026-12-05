using System.Text.Json;
using System.Text.Json.Nodes;
using PMS.Application.Common;
using PMS.Application.DTOs.Requests;
using PMS.Application.DTOs.Responses;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;

namespace PMS.Application.Services.Assistant.Flows;

public sealed class TaskCreateFlow : IAssistantCreateFlow
{
    private readonly IMasterService _masters;
    private readonly ITaskService _tasks;

    public TaskCreateFlow(IMasterService masters, ITaskService tasks)
    {
        _masters = masters;
        _tasks = tasks;
    }

    public string FormType => AppConstants.AssistantFormCreateTask;
    public string CreatePermission => AppConstants.PermTaskCreate;

    public async Task<AssistantFormPayload> BuildFormAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var statuses = await _masters.GetStatusesAsync();
        var priorities = await _masters.GetPrioritiesAsync();
        return new AssistantFormPayload
        {
            FormType = FormType,
            Prefill = new JsonObject(),
            Options = new JsonObject
            {
                ["statuses"] = ToOptions(statuses),
                ["priorities"] = ToOptions(priorities),
            },
        };
    }

    public Task<AssistantValidatedForm> ValidateAsync(JsonNode? formData, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var errors = new List<ApiErrorDetail>();
        var name = FlowJson.Text(formData, AppConstants.AssistantFieldTaskName);
        FlowJson.Require(name, AppConstants.AssistantFieldTaskName, AppConstants.AssistantTaskNameRequiredMessage, errors);
        var projectId = FlowJson.Int(formData, AppConstants.AssistantFieldProjectId, errors);
        var taskListId = FlowJson.Int(formData, AppConstants.AssistantFieldTaskListId, errors);
        var milestoneId = FlowJson.Int(formData, AppConstants.AssistantFieldMilestoneId, errors);
        var assigneeId = FlowJson.Int(formData, AppConstants.AssistantFieldAssigneeId, errors);
        var ownerId = FlowJson.Int(formData, AppConstants.AssistantFieldOwnerId, errors);
        var statusId = FlowJson.Int(formData, AppConstants.AssistantFieldStatusId, errors);
        var priorityId = FlowJson.Int(formData, AppConstants.AssistantFieldPriorityId, errors);
        var description = FlowJson.Text(formData, AppConstants.AssistantFieldDescription);
        FlowJson.ThrowIfAny(errors);

        var request = new CreateTaskRequest(
            TaskName: name!,
            ProjectId: projectId,
            TaskListId: taskListId,
            MilestoneId: milestoneId,
            AssigneeId: assigneeId,
            OwnerId: ownerId,
            StatusId: statusId,
            PriorityId: priorityId,
            Description: description);

        var summary = new List<AssistantSummaryItem>
        {
            new() { Label = "Task", Value = name! },
        };
        if (projectId is int p)
            summary.Add(new() { Label = "Project", Value = p.ToString(System.Globalization.CultureInfo.InvariantCulture) });

        return Task.FromResult(new AssistantValidatedForm
        {
            PayloadJson = JsonSerializer.Serialize(request, FlowJson.Options),
            Summary = summary,
        });
    }

    public async Task<JsonNode> ExecuteAsync(string payloadJson, string actorId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var request = JsonSerializer.Deserialize<CreateTaskRequest>(payloadJson, FlowJson.Options)
            ?? throw new AssistantValidationException(AppConstants.AssistantFormDataMissingMessage, []);
        var created = await _tasks.CreateTaskAsync(request, actorId);
        return JsonSerializer.SerializeToNode(new
        {
            id = created.Id,
            public_id = created.PublicId,
            task_name = created.TaskName,
            project_id = created.ProjectId,
        }, FlowJson.Options)!;
    }

    private static JsonArray ToOptions(IEnumerable<MasterResponse> items)
    {
        var array = new JsonArray();
        foreach (var item in items)
            array.Add(new JsonObject { ["id"] = item.Id, ["name"] = item.Name });
        return array;
    }
}
