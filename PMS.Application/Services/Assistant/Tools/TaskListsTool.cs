using PMS.Application.Common.Interfaces;
using PMS.Application.DTOs.Assistant;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;

namespace PMS.Application.Services.Assistant.Tools;

public sealed class TaskListsTool : AssistantListTool
{
    private readonly ITaskListService _lists;

    public TaskListsTool(IAccessScope scope, IUserService users, ITaskListService lists)
        : base(scope, users, AssistantFilter.Name, AppConstants.AssistantToolTaskLists, AppConstants.AssistantToolTaskListsDescription, AppConstants.AssistantDataTaskLists)
    {
        _lists = lists;
    }

    protected override async Task<AssistantToolResult> FetchAsync(AssistantToolArguments args, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var all = (await _lists.GetTaskListsAsync(null, args.Name)).ToList();
        var items = all.Take(Cap).Select(list => new AssistantToolItem
        {
            Id = list.Id,
            Name = list.Name,
            ProjectId = list.ProjectId,
        }).ToList();
        return AssistantToolResult.Ok(Kind, items, all.Count > items.Count);
    }
}
