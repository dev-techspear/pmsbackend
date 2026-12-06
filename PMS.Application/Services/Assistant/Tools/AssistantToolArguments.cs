using System.Text.Json;
using PMS.Application.Common.Interfaces;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;

namespace PMS.Application.Services.Assistant.Tools;

public sealed class AssistantToolArguments
{
    public string? Error { get; private init; }
    public string Scope { get; private init; } = AppConstants.AssistantToolScopeAll;
    public string? Name { get; private init; }
    public string? PublicId { get; private init; }
    public int? StatusId { get; private init; }
    public int? PriorityId { get; private init; }
    public int? PersonId { get; private init; }

    public static AssistantToolArguments ParseClosed(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new AssistantToolArguments();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return Fail(AppConstants.AssistantToolInvalidArgumentsMessage);
            if (doc.RootElement.EnumerateObject().Any())
                return Fail(AppConstants.AssistantToolUnknownArgumentsMessage);
            return new AssistantToolArguments();
        }
        catch (JsonException)
        {
            return Fail(AppConstants.AssistantToolInvalidArgumentsMessage);
        }
    }

    public static async Task<AssistantToolArguments> ReadAsync(
        string? json,
        AssistantFilter allowed,
        IAccessScope scope,
        IUserService users,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(json)) json = "{}";

        string chosen = AppConstants.AssistantToolScopeAll;
        string? name = null;
        string? publicId = null;
        int? statusId = null;
        int? priorityId = null;
        string? person = null;

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return Fail(AppConstants.AssistantToolInvalidArgumentsMessage);

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                switch (prop.Name)
                {
                    case AppConstants.AssistantToolArgScope:
                        if (prop.Value.ValueKind != JsonValueKind.String)
                            return Fail(AppConstants.AssistantToolInvalidArgumentsMessage);
                        chosen = prop.Value.GetString() ?? "";
                        if (chosen != AppConstants.AssistantToolScopeMine && chosen != AppConstants.AssistantToolScopeAll)
                            return Fail(AppConstants.AssistantToolInvalidArgumentsMessage);
                        break;
                    case AppConstants.AssistantToolArgName:
                        if (!allowed.HasFlag(AssistantFilter.Name))
                            return Fail(AppConstants.AssistantToolUnsupportedFilterMessage);
                        if (!TryText(prop.Value, out name))
                            return Fail(AppConstants.AssistantToolInvalidArgumentsMessage);
                        break;
                    case AppConstants.AssistantToolArgPublicId:
                        if (!allowed.HasFlag(AssistantFilter.PublicId))
                            return Fail(AppConstants.AssistantToolUnsupportedFilterMessage);
                        if (!TryText(prop.Value, out publicId))
                            return Fail(AppConstants.AssistantToolInvalidArgumentsMessage);
                        break;
                    case AppConstants.AssistantToolArgStatusId:
                        if (!allowed.HasFlag(AssistantFilter.Status))
                            return Fail(AppConstants.AssistantToolUnsupportedFilterMessage);
                        if (!TryInt(prop.Value, out statusId))
                            return Fail(AppConstants.AssistantToolInvalidArgumentsMessage);
                        break;
                    case AppConstants.AssistantToolArgPriorityId:
                        if (!allowed.HasFlag(AssistantFilter.Priority))
                            return Fail(AppConstants.AssistantToolUnsupportedFilterMessage);
                        if (!TryInt(prop.Value, out priorityId))
                            return Fail(AppConstants.AssistantToolInvalidArgumentsMessage);
                        break;
                    case AppConstants.AssistantToolArgPerson:
                        if (!allowed.HasFlag(AssistantFilter.Person))
                            return Fail(AppConstants.AssistantToolUnsupportedFilterMessage);
                        if (!TryText(prop.Value, out person))
                            return Fail(AppConstants.AssistantToolInvalidArgumentsMessage);
                        break;
                    default:
                        return Fail(AppConstants.AssistantToolUnknownArgumentsMessage);
                }
            }
        }
        catch (JsonException)
        {
            return Fail(AppConstants.AssistantToolInvalidArgumentsMessage);
        }

        int? personId = null;
        if (chosen == AppConstants.AssistantToolScopeMine)
        {
            if (scope.UserId is not int uid)
                return Fail(AppConstants.AssistantToolNoUserMessage);
            personId = uid;
        }
        else if (!string.IsNullOrWhiteSpace(person))
        {
            var matches = (await users.SearchUsersAsync(person, 2, null)).ToList();
            if (matches.Count == 0) return Fail(AppConstants.AssistantToolPersonNotFoundMessage);
            if (matches.Count > 1) return Fail(AppConstants.AssistantToolPersonAmbiguousMessage);
            personId = matches[0].Id;
        }

        return new AssistantToolArguments
        {
            Scope = chosen,
            Name = name,
            PublicId = publicId,
            StatusId = statusId,
            PriorityId = priorityId,
            PersonId = personId,
        };
    }

    private static AssistantToolArguments Fail(string error) => new() { Error = error };

    private static bool TryText(JsonElement value, out string? text)
    {
        text = null;
        if (value.ValueKind != JsonValueKind.String) return false;
        text = string.IsNullOrWhiteSpace(value.GetString()) ? null : value.GetString();
        return true;
    }

    private static bool TryInt(JsonElement value, out int? number)
    {
        number = null;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var parsed)) return false;
        number = parsed;
        return true;
    }
}
