using System.Text.Json;
using System.Text.Json.Nodes;
using PMS.Application.Common;
using PMS.Application.DTOs.Requests;
using PMS.Application.DTOs.Responses;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;

namespace PMS.Application.Services.Assistant.Flows;

public sealed class ProjectCreateFlow : IAssistantCreateFlow
{
    private readonly IMasterService _masters;
    private readonly IProjectService _projects;

    public ProjectCreateFlow(IMasterService masters, IProjectService projects)
    {
        _masters = masters;
        _projects = projects;
    }

    public string FormType => AppConstants.AssistantFormCreateProject;
    public string CreatePermission => AppConstants.PermProjectCreate;

    public async Task<AssistantFormPayload> BuildFormAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var statuses = await _masters.GetStatusesAsync();
        var priorities = await _masters.GetPrioritiesAsync();
        return new AssistantFormPayload
        {
            FormType = FormType,
            Prefill = new JsonObject
            {
                [AppConstants.AssistantFieldBillingModel] = "Fixed",
                [AppConstants.AssistantFieldProjectType] = "Dev",
            },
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
        var accountName = FlowJson.Text(formData, AppConstants.AssistantFieldAccountName);
        var projectName = FlowJson.Text(formData, AppConstants.AssistantFieldProjectName);
        var customerName = FlowJson.Text(formData, AppConstants.AssistantFieldCustomerName);
        var projectIdSync = FlowJson.Text(formData, AppConstants.AssistantFieldProjectIdSync);
        var billingModel = FlowJson.Text(formData, AppConstants.AssistantFieldBillingModel);
        var projectType = FlowJson.Text(formData, AppConstants.AssistantFieldProjectType);
        FlowJson.Require(accountName, AppConstants.AssistantFieldAccountName, AppConstants.AssistantAccountNameRequiredMessage, errors);
        FlowJson.Require(projectName, AppConstants.AssistantFieldProjectName, AppConstants.AssistantProjectNameRequiredMessage, errors);
        FlowJson.Require(customerName, AppConstants.AssistantFieldCustomerName, AppConstants.AssistantCustomerNameRequiredMessage, errors);
        FlowJson.Require(projectIdSync, AppConstants.AssistantFieldProjectIdSync, AppConstants.AssistantProjectIdSyncRequiredMessage, errors);
        FlowJson.Require(billingModel, AppConstants.AssistantFieldBillingModel, AppConstants.AssistantBillingModelRequiredMessage, errors);
        FlowJson.Require(projectType, AppConstants.AssistantFieldProjectType, AppConstants.AssistantProjectTypeRequiredMessage, errors);
        var ownerId = FlowJson.Int(formData, AppConstants.AssistantFieldOwnerId, errors);
        var statusId = FlowJson.Int(formData, AppConstants.AssistantFieldStatusId, errors);
        var priorityId = FlowJson.Int(formData, AppConstants.AssistantFieldPriorityId, errors);
        var description = FlowJson.Text(formData, AppConstants.AssistantFieldDescription);
        FlowJson.ThrowIfAny(errors);

        var request = new CreateProjectRequest(
            AccountName: accountName!,
            ProjectName: projectName!,
            CustomerName: customerName!,
            ProjectIdSync: projectIdSync!,
            BillingModel: billingModel!,
            ProjectType: projectType!,
            Description: description,
            OwnerId: ownerId,
            StatusId: statusId,
            PriorityId: priorityId);

        return Task.FromResult(new AssistantValidatedForm
        {
            PayloadJson = JsonSerializer.Serialize(request, FlowJson.Options),
            Summary =
            [
                new() { Label = "Project", Value = projectName! },
                new() { Label = "Account", Value = accountName! },
                new() { Label = "Customer", Value = customerName! },
            ],
        });
    }

    public async Task<JsonNode> ExecuteAsync(string payloadJson, string actorId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var request = JsonSerializer.Deserialize<CreateProjectRequest>(payloadJson, FlowJson.Options)
            ?? throw new AssistantValidationException(AppConstants.AssistantFormDataMissingMessage, []);
        var created = await _projects.CreateProjectAsync(request, actorId);
        return JsonSerializer.SerializeToNode(new
        {
            id = created.Id,
            public_id = created.PublicId,
            project_name = created.ProjectName,
            account_name = created.AccountName,
            customer_name = created.CustomerName,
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
