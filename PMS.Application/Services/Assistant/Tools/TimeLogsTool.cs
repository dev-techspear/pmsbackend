using PMS.Application.Common.Interfaces;
using PMS.Application.DTOs.Assistant;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;

namespace PMS.Application.Services.Assistant.Tools;

public sealed class TimeLogsTool : AssistantListTool
{
    private readonly ITimeLogService _logs;

    public TimeLogsTool(IAccessScope scope, IUserService users, ITimeLogService logs)
        : base(
            scope,
            users,
            AssistantFilter.Name | AssistantFilter.PublicId | AssistantFilter.Person,
            AppConstants.AssistantToolTimeLogs,
            AppConstants.AssistantToolTimeLogsDescription,
            AppConstants.AssistantDataTimeLogs)
    {
        _logs = logs;
    }

    protected override async Task<AssistantToolResult> FetchAsync(AssistantToolArguments args, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var page = await _logs.GetTimeLogsAsync(0, Cap, null, null, args.PersonId, null, args.Name, args.PublicId);
        var items = page.Items.Select(log => new AssistantToolItem
        {
            Id = log.Id,
            PublicId = log.PublicId,
            Name = log.LogTitle,
            ProjectId = log.ProjectId,
            PersonId = log.UserId,
            Hours = log.DailyLogHours,
        }).ToList();
        return AssistantToolResult.Ok(Kind, items, page.Total > items.Count);
    }
}
