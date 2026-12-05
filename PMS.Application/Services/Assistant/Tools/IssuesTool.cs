using PMS.Application.Common.Interfaces;
using PMS.Application.DTOs.Assistant;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;

namespace PMS.Application.Services.Assistant.Tools;

public sealed class IssuesTool : AssistantListTool
{
    private readonly IIssueService _issues;

    public IssuesTool(IAccessScope scope, IUserService users, IIssueService issues)
        : base(scope, users, ProjectsTool.Filters, AppConstants.AssistantToolIssues, AppConstants.AssistantToolIssuesDescription, AppConstants.AssistantDataIssues)
    {
        _issues = issues;
    }

    protected override async Task<AssistantToolResult> FetchAsync(AssistantToolArguments args, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var page = await _issues.GetIssuesAsync(
            0, Cap, null, args.StatusId, null, null,
            args.Name, args.PublicId, args.PriorityId, args.PersonId);
        var items = page.Items.Select(issue => new AssistantToolItem
        {
            Id = issue.Id,
            PublicId = issue.PublicId,
            Name = issue.BugName,
            ProjectId = issue.ProjectId,
            StatusId = issue.StatusId,
            PriorityId = issue.PriorityId,
            PersonId = issue.AssigneeId ?? issue.ReporterId,
        }).ToList();
        return AssistantToolResult.Ok(Kind, items, page.Total > items.Count);
    }
}
