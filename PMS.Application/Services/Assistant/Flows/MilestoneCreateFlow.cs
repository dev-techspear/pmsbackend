using System.Text.Json;
using System.Text.Json.Nodes;
using PMS.Application.Common;
using PMS.Application.DTOs.Requests;
using PMS.Application.DTOs.Responses;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;

namespace PMS.Application.Services.Assistant.Flows;

public sealed class MilestoneCreateFlow : IAssistantCreateFlow
{
    private readonly IMasterService _masters;
    private readonly IMilestoneService _milestones;

    public MilestoneCreateFlow(IMasterService masters, IMilestoneService milestones)
    {
        _masters = masters;
        _milestones = milestones;
    }

    public string FormType => AppConstants.AssistantFormCreateMilestone;
    public string CreatePermission => AppConstants.PermMilestoneCreate;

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
        var name = FlowJson.Text(formData, AppConstants.AssistantFieldMilestoneName);
        FlowJson.Require(name, AppConstants.AssistantFieldMilestoneName, AppConstants.AssistantMilestoneNameRequiredMessage, errors);
        var projectId = FlowJson.Int(formData, AppConstants.AssistantFieldProjectId, errors);
        if (projectId is null)
            errors.Add(new ApiErrorDetail { Field = AppConstants.AssistantFieldProjectId, Message = AppConstants.AssistantMilestoneProjectRequiredMessage });
        var ownerId = FlowJson.Int(formData, AppConstants.AssistantFieldOwnerId, errors);
        var statusId = FlowJson.Int(formData, AppConstants.AssistantFieldStatusId, errors);
        var priorityId = FlowJson.Int(formData, AppConstants.AssistantFieldPriorityId, errors);
        var description = FlowJson.Text(formData, AppConstants.AssistantFieldDescription);
        FlowJson.ThrowIfAny(errors);

        var request = new CreateMilestoneRequest(
            MilestoneName: name!,
            ProjectId: projectId,
            OwnerId: ownerId,
            StatusId: statusId,
            PriorityId: priorityId,
            Description: description);

        return Task.FromResult(new AssistantValidatedForm
        {
            PayloadJson = JsonSerializer.Serialize(request, FlowJson.Options),
            Summary =
            [
                new() { Label = "Milestone", Value = name! },
                new() { Label = "Project", Value = projectId!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) },
            ],
        });
    }

    public async Task<JsonNode> ExecuteAsync(string payloadJson, string actorId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var request = JsonSerializer.Deserialize<CreateMilestoneRequest>(payloadJson, FlowJson.Options)
            ?? throw new AssistantValidationException(AppConstants.AssistantFormDataMissingMessage, []);
        var created = await _milestones.CreateMilestoneAsync(request, actorId);
        return JsonSerializer.SerializeToNode(new
        {
            id = created.Id,
            public_id = created.PublicId,
            milestone_name = created.MilestoneName,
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
