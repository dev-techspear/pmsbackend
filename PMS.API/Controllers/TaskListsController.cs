using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PMS.Application.Common;
using PMS.Application.DTOs.Requests;
using PMS.Application.DTOs.Responses;
using PMS.Domain.Constants;
using PMS.Application.Services.Interfaces;

namespace PMS.API.Controllers;

// Route is "tasklists" (no hyphen) — matches pmsfrontend's tasklistsService
// (src/api/services/tasklists.service.ts).
[Route("api/v1/tasklists")]
[Authorize]
public class TaskListsController : BaseController
{
    private readonly ITaskListService _taskListService;

    public TaskListsController(ITaskListService taskListService)
    {
        _taskListService = taskListService;
    }

    [HttpPost]
    public async Task<IActionResult> CreateTaskList([FromBody] CreateTaskListRequest request)
    {
        var actorId = CurrentUserId;
        var result = await _taskListService.CreateTaskListAsync(request, actorId);
        return CreatedResult(result);
    }

    /// <summary>
    /// With page, page_size or sort: the paged list contract (items, total, pagination). Without them: the plain array
    /// the existing screens read, kept for one release.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> ReadTaskLists(
        [FromQuery(Name = "project_id")] int? projectId = null,
        [FromQuery(Name = "milestone_id")] int? milestoneId = null,
        [FromQuery] string? search = null,
        [FromQuery] int? page = null,
        [FromQuery(Name = "page_size")] int? pageSize = null,
        [FromQuery] string? sort = null)
    {
        if (page == null && pageSize == null && sort == null)
            return OkResult(await _taskListService.GetTaskListsAsync(projectId, search));

        int skip = 0, limit = AppConstants.ListDefaultPageSize;
        var invalid = ResolveListQuery(page ?? 1, pageSize ?? limit, sort, ListSort.TaskLists, ref skip, ref limit);
        if (invalid != null) return invalid;
        var result = await _taskListService.GetTaskListPageAsync(projectId, milestoneId, search, skip, limit, sort);
        return OkResult(result with { Pagination = PaginationMeta.For(skip, limit, result.Total) });
    }

    [HttpGet("{taskListId:int}")]
    public async Task<IActionResult> ReadTaskList(int taskListId)
    {
        var result = await _taskListService.GetTaskListByIdAsync(taskListId);
        if (result == null) return NotFoundResult("Task list not found.");
        return OkResult(result);
    }

    [HttpPut("{taskListId:int}")]
    public async Task<IActionResult> UpdateTaskList(int taskListId, [FromBody] TaskListUpdateRequest request)
    {
        var actorId = CurrentUserId;
        var result = await _taskListService.UpdateTaskListAsync(taskListId, request, actorId);
        if (result == null) return NotFoundResult("Task list not found.");
        return OkResult(result);
    }

    [HttpDelete("{taskListId:int}")]
    public async Task<IActionResult> DeleteTaskList(int taskListId)
    {
        var actorId = CurrentUserId;
        var success = await _taskListService.DeleteTaskListAsync(taskListId, actorId);
        if (!success) return NotFoundResult("Task list not found.");
        return NoContentResult();
    }
}
