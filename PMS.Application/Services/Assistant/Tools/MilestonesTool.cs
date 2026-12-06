using PMS.Application.Common.Interfaces;
using PMS.Application.DTOs.Assistant;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;

namespace PMS.Application.Services.Assistant.Tools;

public sealed class MilestonesTool : AssistantListTool
{
    private readonly IMilestoneService _milestones;

    public MilestonesTool(IAccessScope scope, IUserService users, IMilestoneService milestones)
        : base(scope, users, ProjectsTool.Filters, AppConstants.AssistantToolMilestones, AppConstants.AssistantToolMilestonesDescription, AppConstants.AssistantDataMilestones)
    {
        _milestones = milestones;
    }

    protected override async Task<AssistantToolResult> FetchAsync(AssistantToolArguments args, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var page = await _milestones.GetMilestonesAsync(
            0, Cap, null, args.StatusId, args.Name, args.PublicId, args.PriorityId, args.PersonId);
        var items = page.Items.Select(m => new AssistantToolItem
        {
            Id = m.Id,
            PublicId = m.PublicId,
            Name = m.MilestoneName,
            ProjectId = m.ProjectId,
            StatusId = m.StatusId,
            PriorityId = m.PriorityId,
            PersonId = m.OwnerId,
        }).ToList();
        return AssistantToolResult.Ok(Kind, items, page.Total > items.Count);
    }
}
