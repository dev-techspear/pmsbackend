using PMS.Application.Common.Interfaces;
using PMS.Application.DTOs.Assistant;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;

namespace PMS.Application.Services.Assistant.Tools;

public sealed class TasksTool : AssistantListTool
{
    private readonly ITaskService _tasks;

    public TasksTool(IAccessScope scope, IUserService users, ITaskService tasks)
        : base(scope, users, ProjectsTool.Filters, AppConstants.AssistantToolTasks, AppConstants.AssistantToolTasksDescription, AppConstants.AssistantDataTasks)
    {
        _tasks = tasks;
    }

    protected override async Task<AssistantToolResult> FetchAsync(AssistantToolArguments args, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var page = await _tasks.GetTasksAsync(
            0, Cap, null, null, args.StatusId, null,
            search: args.Name, publicId: args.PublicId, priorityId: args.PriorityId, personId: args.PersonId);
        var items = page.Items.Select(t => new AssistantToolItem
        {
            Id = t.Id,
            PublicId = t.PublicId,
            Name = t.TaskName,
            ProjectId = t.ProjectId,
            StatusId = t.StatusId,
            PriorityId = t.PriorityId,
            PersonId = t.AssigneeId ?? t.OwnerId,
        }).ToList();
        return AssistantToolResult.Ok(Kind, items, page.Total > items.Count);
    }
}
