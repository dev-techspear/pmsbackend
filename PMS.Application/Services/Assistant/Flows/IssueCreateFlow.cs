using System.Text.Json;
using System.Text.Json.Nodes;
using PMS.Application.Common;
using PMS.Application.DTOs.Requests;
using PMS.Application.DTOs.Responses;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;

namespace PMS.Application.Services.Assistant.Flows;

public sealed class IssueCreateFlow : IAssistantCreateFlow
{
    private readonly IMasterService _masters;
    private readonly IIssueService _issues;

    public IssueCreateFlow(IMasterService masters, IIssueService issues)
    {
        _masters = masters;
        _issues = issues;
    }

    public string FormType => AppConstants.AssistantFormCreateIssue;
    public string CreatePermission => AppConstants.PermIssueCreate;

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
        var bugName = FlowJson.Text(formData, AppConstants.AssistantFieldBugName);
        FlowJson.Require(bugName, AppConstants.AssistantFieldBugName, AppConstants.AssistantBugNameRequiredMessage, errors);
        var projectId = FlowJson.Int(formData, AppConstants.AssistantFieldProjectId, errors);
        if (projectId is null)
            errors.Add(new ApiErrorDetail { Field = AppConstants.AssistantFieldProjectId, Message = AppConstants.AssistantIssueProjectRequiredMessage });
        var milestoneId = FlowJson.Int(formData, AppConstants.AssistantFieldMilestoneId, errors);
        var assigneeId = FlowJson.Int(formData, AppConstants.AssistantFieldAssigneeId, errors);
        var statusId = FlowJson.Int(formData, AppConstants.AssistantFieldStatusId, errors);
        var priorityId = FlowJson.Int(formData, AppConstants.AssistantFieldPriorityId, errors);
        var description = FlowJson.Text(formData, AppConstants.AssistantFieldDescription);
        FlowJson.ThrowIfAny(errors);

        var request = new CreateIssueRequest(
            BugName: bugName!,
            ProjectId: projectId,
            MilestoneId: milestoneId,
            AssigneeId: assigneeId,
            StatusId: statusId,
            PriorityId: priorityId,
            Description: description);

        return Task.FromResult(new AssistantValidatedForm
        {
            PayloadJson = JsonSerializer.Serialize(request, FlowJson.Options),
            Summary =
            [
                new() { Label = "Issue", Value = bugName! },
                new() { Label = "Project", Value = projectId!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) },
            ],
        });
    }

    public async Task<JsonNode> ExecuteAsync(string payloadJson, string actorId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var request = JsonSerializer.Deserialize<CreateIssueRequest>(payloadJson, FlowJson.Options)
            ?? throw new AssistantValidationException(AppConstants.AssistantFormDataMissingMessage, []);
        var created = await _issues.CreateIssueAsync(request, actorId);
        return JsonSerializer.SerializeToNode(new
        {
            id = created.Id,
            public_id = created.PublicId,
            bug_name = created.BugName,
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
