using System.Text.Json;
using System.Text.Json.Nodes;
using PMS.Application.Common;
using PMS.Application.DTOs.Requests;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;

namespace PMS.Application.Services.Assistant.Flows;

public sealed class TaskListCreateFlow : IAssistantCreateFlow
{
    private readonly ITaskListService _lists;

    public TaskListCreateFlow(ITaskListService lists)
    {
        _lists = lists;
    }

    public string FormType => AppConstants.AssistantFormCreateTaskList;
    public string CreatePermission => AppConstants.PermTaskListCreate;

    public Task<AssistantFormPayload> BuildFormAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new AssistantFormPayload
        {
            FormType = FormType,
            Prefill = new JsonObject(),
            Options = new JsonObject(),
        });
    }

    public Task<AssistantValidatedForm> ValidateAsync(JsonNode? formData, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var errors = new List<ApiErrorDetail>();
        var name = FlowJson.Text(formData, AppConstants.AssistantFieldName);
        FlowJson.Require(name, AppConstants.AssistantFieldName, AppConstants.AssistantTaskListNameRequiredMessage, errors);
        var projectId = FlowJson.Int(formData, AppConstants.AssistantFieldProjectId, errors);
        if (projectId is null)
            errors.Add(new ApiErrorDetail { Field = AppConstants.AssistantFieldProjectId, Message = AppConstants.AssistantTaskListProjectRequiredMessage });
        var milestoneId = FlowJson.Int(formData, AppConstants.AssistantFieldMilestoneId, errors);
        var description = FlowJson.Text(formData, AppConstants.AssistantFieldDescription);
        FlowJson.ThrowIfAny(errors);

        var request = new CreateTaskListRequest(projectId!.Value, name!, milestoneId, description);
        return Task.FromResult(new AssistantValidatedForm
        {
            PayloadJson = JsonSerializer.Serialize(request, FlowJson.Options),
            Summary =
            [
                new() { Label = "Task list", Value = name! },
                new() { Label = "Project", Value = projectId.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) },
            ],
        });
    }

    public async Task<JsonNode> ExecuteAsync(string payloadJson, string actorId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var request = JsonSerializer.Deserialize<CreateTaskListRequest>(payloadJson, FlowJson.Options)
            ?? throw new AssistantValidationException(AppConstants.AssistantFormDataMissingMessage, []);
        var created = await _lists.CreateTaskListAsync(request, actorId);
        return JsonSerializer.SerializeToNode(new
        {
            id = created.Id,
            name = created.Name,
            project_id = created.ProjectId,
        }, FlowJson.Options)!;
    }
}
