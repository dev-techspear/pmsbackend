using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using PMS.Application.Common;
using PMS.Application.Common.Interfaces;
using PMS.Application.DTOs.Responses;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;
using PMS.Domain.Entities;

namespace PMS.Application.Services.Assistant.Flows;

public sealed class AssistantFlowEngine : IAssistantFlowEngine
{
    private readonly IReadOnlyDictionary<string, IAssistantCreateFlow> _flows;
    private readonly IAccessScope _scope;
    private readonly IApplicationDbContext _db;
    private readonly IAssistantHistoryService _history;

    public AssistantFlowEngine(
        IEnumerable<IAssistantCreateFlow> flows,
        IAccessScope scope,
        IApplicationDbContext db,
        IAssistantHistoryService history)
    {
        _flows = flows.ToDictionary(f => f.FormType, StringComparer.Ordinal);
        _scope = scope;
        _db = db;
        _history = history;
        FormTypes = _flows.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
    }

    public IReadOnlyList<string> FormTypes { get; }

    public async Task<AssistantChatResponse> RequestFormAsync(int userId, string formType, CancellationToken cancellationToken = default)
    {
        var flow = Flow(formType);
        EnsurePermission(flow, AppConstants.AssistantFormPermissionMessage);
        var form = await flow.BuildFormAsync(cancellationToken);
        var data = new JsonObject
        {
            ["form_type"] = form.FormType,
            ["prefill"] = form.Prefill,
            ["options"] = form.Options,
        };
        var text = "Please fill in this form.";
        await _history.AppendAsync(userId, AppConstants.AssistantRoleAssistant, text, AppConstants.AssistantResponseForm, data.ToJsonString(), cancellationToken);
        var session = await _history.GetSessionAsync(userId, cancellationToken);
        return new AssistantChatResponse
        {
            SessionId = session.SessionId,
            ResponseType = AppConstants.AssistantResponseForm,
            Response = text,
            Data = data,
        };
    }

    public async Task<AssistantChatResponse> SubmitFormAsync(int userId, string? formType, JsonNode? formData, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(formType))
            throw new AssistantValidationException(AppConstants.AssistantFormUnknownMessage, [new ApiErrorDetail { Field = AppConstants.AssistantFieldFormType, Message = AppConstants.AssistantFormUnknownMessage }]);
        if (formData is null)
            throw new AssistantValidationException(AppConstants.AssistantFormDataMissingMessage, [new ApiErrorDetail { Field = AppConstants.AssistantFieldFormData, Message = AppConstants.AssistantFormDataMissingMessage }]);

        var flow = Flow(formType);
        EnsurePermission(flow, AppConstants.AssistantFormPermissionMessage);
        var validated = await flow.ValidateAsync(formData, cancellationToken);

        var session = await _history.GetSessionAsync(userId, cancellationToken);
        var now = DateTime.UtcNow;
        var pending = new AssistantPendingOperation
        {
            SessionId = session.SessionId,
            UserId = userId,
            FormType = flow.FormType,
            PayloadJson = validated.PayloadJson,
            ExpiresAt = now.AddMinutes(AppConstants.AssistantPendingOperationMinutes),
            CreatedAt = now,
        };
        _db.AssistantPendingOperations.Add(pending);
        await _db.SaveChangesAsync(cancellationToken);

        var summary = new JsonArray();
        foreach (var item in validated.Summary)
            summary.Add(new JsonObject { ["label"] = item.Label, ["value"] = item.Value });

        var data = new JsonObject
        {
            ["operation_id"] = pending.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["form_type"] = flow.FormType,
            ["summary"] = summary,
            ["expires_at"] = pending.ExpiresAt,
        };
        var text = "Confirm to create this, or cancel.";
        await _history.AppendAsync(userId, AppConstants.AssistantRoleAssistant, text, AppConstants.AssistantResponseConfirmation, data.ToJsonString(), cancellationToken);
        session = await _history.GetSessionAsync(userId, cancellationToken);
        return new AssistantChatResponse
        {
            SessionId = session.SessionId,
            ResponseType = AppConstants.AssistantResponseConfirmation,
            Response = text,
            Data = data,
        };
    }

    public async Task<AssistantChatResponse> ConfirmAsync(int userId, string? operationId, CancellationToken cancellationToken = default)
    {
        var pending = await LoadOwnedAsync(userId, operationId, cancellationToken);
        if (pending.ConsumedAt != null)
        {
            var prior = string.IsNullOrWhiteSpace(pending.ResultJson) ? new JsonObject() : JsonNode.Parse(pending.ResultJson);
            var session = await _history.GetSessionAsync(userId, cancellationToken);
            return new AssistantChatResponse
            {
                SessionId = session.SessionId,
                ResponseType = AppConstants.AssistantResponseChat,
                Response = "Already created.",
                Data = prior,
            };
        }

        if (pending.ExpiresAt <= DateTime.UtcNow)
            throw new AssistantValidationException(AppConstants.AssistantOperationExpiredMessage, [new ApiErrorDetail { Field = AppConstants.AssistantFieldOperationId, Message = AppConstants.AssistantOperationExpiredMessage }]);

        var flow = Flow(pending.FormType);
        EnsurePermission(flow, AppConstants.AssistantConfirmForbiddenMessage);

        var created = await flow.ExecuteAsync(pending.PayloadJson, userId.ToString(System.Globalization.CultureInfo.InvariantCulture), cancellationToken);
        pending.ConsumedAt = DateTime.UtcNow;
        pending.ResultJson = created.ToJsonString();
        await _db.SaveChangesAsync(cancellationToken);

        var text = "Created.";
        await _history.AppendAsync(userId, AppConstants.AssistantRoleAssistant, text, AppConstants.AssistantResponseChat, pending.ResultJson, cancellationToken);
        var after = await _history.GetSessionAsync(userId, cancellationToken);
        return new AssistantChatResponse
        {
            SessionId = after.SessionId,
            ResponseType = AppConstants.AssistantResponseChat,
            Response = text,
            Data = created,
        };
    }

    public async Task<AssistantChatResponse> CancelAsync(int userId, string? operationId, CancellationToken cancellationToken = default)
    {
        var pending = await LoadOwnedAsync(userId, operationId, cancellationToken);
        if (pending.ConsumedAt == null)
        {
            _db.AssistantPendingOperations.Remove(pending);
            await _db.SaveChangesAsync(cancellationToken);
        }

        var text = AppConstants.AssistantCancelMessage;
        await _history.AppendAsync(userId, AppConstants.AssistantRoleAssistant, text, AppConstants.AssistantResponseChat, null, cancellationToken);
        var session = await _history.GetSessionAsync(userId, cancellationToken);
        return new AssistantChatResponse
        {
            SessionId = session.SessionId,
            ResponseType = AppConstants.AssistantResponseChat,
            Response = text,
            Data = null,
        };
    }

    private IAssistantCreateFlow Flow(string formType)
    {
        if (!_flows.TryGetValue(formType, out var flow))
            throw new AssistantValidationException(AppConstants.AssistantFormUnknownMessage, [new ApiErrorDetail { Field = AppConstants.AssistantFieldFormType, Message = AppConstants.AssistantFormUnknownMessage }]);
        return flow;
    }

    private void EnsurePermission(IAssistantCreateFlow flow, string message)
    {
        if (_scope.IsAdmin) return;
        if (_scope.Level(flow.CreatePermission) == null)
            throw new AssistantForbiddenException(message);
    }

    private async Task<AssistantPendingOperation> LoadOwnedAsync(int userId, string? operationId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(operationId) || !int.TryParse(operationId, out var id))
            throw new AssistantValidationException(AppConstants.AssistantOperationMissingMessage, [new ApiErrorDetail { Field = AppConstants.AssistantFieldOperationId, Message = AppConstants.AssistantOperationMissingMessage }]);

        var pending = await _db.AssistantPendingOperations.FirstOrDefaultAsync(o => o.Id == id && o.UserId == userId, cancellationToken);
        if (pending == null)
            throw new AssistantNotFoundException(AppConstants.AssistantOperationNotFoundMessage);
        return pending;
    }
}
