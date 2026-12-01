using PMS.Application.Common.Interfaces;
using PMS.Application.DTOs.Assistant;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;

namespace PMS.Application.Services.Assistant.Tools;

public sealed class ProjectsTool : AssistantListTool
{
    public const AssistantFilter Filters =
        AssistantFilter.Name | AssistantFilter.PublicId | AssistantFilter.Status | AssistantFilter.Priority | AssistantFilter.Person;

    private readonly IProjectService _projects;

    public ProjectsTool(IAccessScope scope, IUserService users, IProjectService projects)
        : base(scope, users, Filters, AppConstants.AssistantToolProjects, AppConstants.AssistantToolProjectsDescription, AppConstants.AssistantDataProjects)
    {
        _projects = projects;
    }

    protected override async Task<AssistantToolResult> FetchAsync(AssistantToolArguments args, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var page = await _projects.GetProjectsAsync(0, Cap, args.Name, args.StatusId, null, args.PublicId, args.PriorityId, args.PersonId);
        var items = page.Items.Select(p => new AssistantToolItem
        {
            Id = p.Id,
            PublicId = p.PublicId,
            Name = p.ProjectName,
            StatusId = p.StatusId,
            PriorityId = p.PriorityId,
            PersonId = p.OwnerId,
        }).ToList();
        return AssistantToolResult.Ok(Kind, items, page.Total > items.Count);
    }
}
