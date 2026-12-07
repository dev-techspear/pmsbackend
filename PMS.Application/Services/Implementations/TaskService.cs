using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PMS.Application.Common;
using PMS.Application.Common.Interfaces;
using PMS.Application.DTOs.Requests;
using PMS.Application.DTOs.Responses;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;
using PMS.Domain.Entities;
using Task = System.Threading.Tasks.Task;
using TaskEntity = PMS.Domain.Entities.Task;

namespace PMS.Application.Services.Implementations;

public class TaskService : BaseService<TaskService>, ITaskService
{
    private readonly IApplicationDbContext _context;
    private readonly IAccessScope _scope;

    public TaskService(ILogger<TaskService> logger, IApplicationDbContext context, IAccessScope scope) : base(logger)
    {
        _context = context;
        _scope = scope;
    }

    private sealed record SubtaskStats(int Count, int Done, decimal Hours);

    /// <summary>
    /// Turns the people a caller named (by id and/or e-mail) into users. Null = the caller said nothing
    /// (leave as is); an empty list = explicitly nobody. An e-mail that matches no PMS user is an error
    /// rather than being dropped, so an assignment never silently fails to happen.
    /// </summary>
    private async Task<List<User>?> ResolvePeopleAsync(IEnumerable<int>? ids, IEnumerable<string>? emails)
    {
        if (ids == null && emails == null) return null;
        var idList = (ids ?? []).Distinct().ToList();
        var wanted = (emails ?? []).Select(e => (e ?? string.Empty).Trim().ToLowerInvariant())
            .Where(e => e.Length > 0).Distinct().ToList();

        var users = new List<User>();
        if (idList.Count > 0)
            users.AddRange((await _context.Users.Where(u => idList.Contains(u.Id)).ToListAsync()).OrderBy(u => idList.IndexOf(u.Id)));
        if (wanted.Count > 0)
        {
            var byEmail = await _context.Users.Where(u => wanted.Contains(u.Email.ToLower())).ToListAsync();
            var missing = wanted.Except(byEmail.Select(u => u.Email.ToLowerInvariant())).ToList();
            if (missing.Count > 0)
                throw new InvalidOperationException(
                    $"These people are not PMS users yet: {string.Join(", ", missing)}. Add them under Users first.");
            // keep the order the caller listed: the first person becomes the task's main owner/assignee
            users.AddRange(byEmail.OrderBy(u => wanted.IndexOf(u.Email.ToLowerInvariant())));
        }
        return users.GroupBy(u => u.Id).Select(g => g.First()).ToList();
    }

    /// <summary>Sub-task counters for a page of parents, in one grouped query (no per-row lookups).</summary>
    private async Task<Dictionary<int, SubtaskStats>> StatsForAsync(IEnumerable<int> parentIds)
    {
        var ids = parentIds.Distinct().ToList();
        if (ids.Count == 0) return new();
        var rows = await _context.Tasks.ScopeTasks(_scope)
            .Where(t => t.ParentTaskId != null && ids.Contains(t.ParentTaskId.Value))
            .Select(t => new
            {
                Parent = t.ParentTaskId!.Value,
                t.CachedTimelogTotal,
                Done = t.StatusMaster != null
                       && (t.StatusMaster.Value.ToLower() == AppConstants.TaskStatusCompleted
                           || t.StatusMaster.Label.ToLower() == AppConstants.TaskStatusCompleted),
            })
            .ToListAsync();
        return rows.GroupBy(r => r.Parent).ToDictionary(
            g => g.Key, g => new SubtaskStats(g.Count(), g.Count(x => x.Done), g.Sum(x => x.CachedTimelogTotal)));
    }

    private IQueryable<TaskEntity> IncludeGraph(IQueryable<TaskEntity> query, bool scoped = true) =>
        (scoped ? query.ScopeTasks(_scope) : query)
        .Include(t => t.StatusMaster)
        .Include(t => t.PriorityMaster)
        .Include(t => t.Assignee)
        .Include(t => t.Owners)
        .Include(t => t.Assignees)
        .Include(t => t.Project)
        .Include(t => t.TaskList)
        .Include(t => t.Milestone)
        .Include(t => t.AssociatedTeam);

    public async Task<TaskResponse> CreateTaskAsync(CreateTaskRequest request, string actorId)
    {
        return await ExecuteAsync(async () =>
        {
            // A sub-task lives wherever its parent lives: same project, task list and milestone.
            TaskEntity? parent = null;
            if (request.ParentTaskId.HasValue)
            {
                parent = await _context.Tasks.ScopeTasks(_scope).FirstOrDefaultAsync(t => t.Id == request.ParentTaskId.Value)
                         ?? throw new InvalidOperationException("Parent task not found.");
                if (parent.ParentTaskId != null)
                    throw new InvalidOperationException(
                        $"Tasks can only be nested {AppConstants.MaxTaskDepth} levels deep: a sub-task cannot have sub-tasks of its own.");
            }
            var projectId = parent != null ? parent.ProjectId : request.ProjectId;
            await _context.EnsureProjectAccessAsync(_scope, projectId);
            int? createdById = int.TryParse(actorId, out var aid) ? aid : null;
            var publicId = "TSK-" + Guid.NewGuid().ToString("N").Substring(0, 8).ToUpper();

            var task = new TaskEntity
            {
                PublicId = publicId,
                TaskName = request.TaskName,
                ProjectId = projectId,
                TaskListId = parent != null ? parent.TaskListId : request.TaskListId,
                MilestoneId = parent != null ? parent.MilestoneId : request.MilestoneId,
                ParentTaskId = parent?.Id,
                AssociatedTeamId = request.AssociatedTeamId,
                AssigneeId = request.AssigneeId,
                CreatedById = createdById,
                OwnerId = request.OwnerId,
                StatusId = request.StatusId,
                PriorityId = request.PriorityId,
                Description = request.Description,
                Tags = request.Tags,
                StartDate = request.StartDate,
                DueDate = request.DueDate,
                Duration = request.Duration,
                EstimatedHours = request.EstimatedHours,
                BillingType = request.BillingType,
            };

            var ownerUsers = await ResolvePeopleAsync(request.OwnerIds, request.OwnerEmails);
            var assigneeUsers = await ResolvePeopleAsync(request.AssigneeIds, request.AssigneeEmails);
            foreach (var o in ownerUsers ?? []) task.Owners.Add(o);
            foreach (var a in assigneeUsers ?? []) task.Assignees.Add(a);
            // The single "owner"/"assignee" columns drive the list views: default them to the first person named.
            if (task.OwnerId == null) task.OwnerId = ownerUsers?.FirstOrDefault()?.Id;
            if (task.AssigneeId == null) task.AssigneeId = assigneeUsers?.FirstOrDefault()?.Id;

            _context.Tasks.Add(task);
            await _context.SaveChangesAsync();

            var reloaded = await IncludeGraph(_context.Tasks, scoped: false).FirstAsync(t => t.Id == task.Id);
            return MapToTaskResponse(reloaded);
        }, nameof(CreateTaskAsync));
    }

    public async Task<TaskPagedResponseDto> GetTasksAsync(int skip, int limit, int? projectId, int? taskListId, int? statusId, int? assigneeId, int? parentTaskId = null, bool topLevelOnly = false, string? search = null, string? publicId = null, int? priorityId = null, int? personId = null, string? sort = null)
    {
        return await ExecuteAsync(async () =>
        {
            var queryable = IncludeGraph(_context.Tasks).AsQueryable();

            if (projectId.HasValue) queryable = queryable.Where(t => t.ProjectId == projectId);
            if (taskListId.HasValue) queryable = queryable.Where(t => t.TaskListId == taskListId);
            if (statusId.HasValue) queryable = queryable.Where(t => t.StatusId == statusId);
            if (assigneeId.HasValue) queryable = queryable.Where(t => t.AssigneeId == assigneeId);
            if (parentTaskId.HasValue) queryable = queryable.Where(t => t.ParentTaskId == parentTaskId);
            if (topLevelOnly) queryable = queryable.Where(t => t.ParentTaskId == null);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.ToLower();
                queryable = queryable.Where(t => t.TaskName.ToLower().Contains(term));
            }
            if (!string.IsNullOrWhiteSpace(publicId)) queryable = queryable.Where(t => t.PublicId == publicId);
            if (priorityId.HasValue) queryable = queryable.Where(t => t.PriorityId == priorityId);
            if (personId.HasValue)
            {
                queryable = queryable.Where(t => t.AssigneeId == personId || t.OwnerId == personId
                    || t.Assignees.Any(u => u.Id == personId) || t.Owners.Any(u => u.Id == personId));
            }

            var total = await queryable.CountAsync();
            var items = await ListSort.Apply(queryable, sort, ListSort.Tasks, t => t.Id).Skip(skip).Take(limit).ToListAsync();

            var stats = await StatsForAsync(items.Select(t => t.Id));
            return new TaskPagedResponseDto(total, items.Select(t => MapToTaskResponse(t, stats.GetValueOrDefault(t.Id))));
        }, nameof(GetTasksAsync));
    }

    public async Task<IEnumerable<TaskResponse>> SearchTasksAsync(string query, int limit)
    {
        return await ExecuteAsync(async () =>
        {
            var queryable = IncludeGraph(_context.Tasks).AsQueryable();
            if (!string.IsNullOrWhiteSpace(query))
            {
                var term = query.ToLower();
                queryable = queryable.Where(t => t.TaskName.ToLower().Contains(term));
            }
            var items = await queryable.OrderBy(t => t.TaskName).Take(limit).ToListAsync();
            var stats = await StatsForAsync(items.Select(t => t.Id));
            return items.Select(t => MapToTaskResponse(t, stats.GetValueOrDefault(t.Id)));
        }, nameof(SearchTasksAsync));
    }

    public async Task<TaskResponse?> GetTaskByIdAsync(int taskId)
    {
        return await ExecuteAsync(async () =>
        {
            var task = await IncludeGraph(_context.Tasks).FirstOrDefaultAsync(t => t.Id == taskId);
            if (task == null) return null;
            var stats = await StatsForAsync([task.Id]);
            return MapToTaskResponse(task, stats.GetValueOrDefault(task.Id));
        }, nameof(GetTaskByIdAsync));
    }

    public async Task<TaskResponse?> UpdateTaskAsync(int taskId, TaskUpdateRequest request, string actorId)
    {
        return await ExecuteAsync(async () =>
        {
            var task = await IncludeGraph(_context.Tasks).FirstOrDefaultAsync(t => t.Id == taskId);
            if (task == null) return null;

            if (task.ParentTaskId != null
                && ((request.TaskListId.HasValue && request.TaskListId != task.TaskListId)
                    || (request.MilestoneId.HasValue && request.MilestoneId != task.MilestoneId)))
                throw new InvalidOperationException("A sub-task follows its parent's task list and milestone; change them on the parent.");

            if (request.TaskName != null) task.TaskName = request.TaskName;
            if (request.TaskListId.HasValue) task.TaskListId = request.TaskListId;
            if (request.MilestoneId.HasValue) task.MilestoneId = request.MilestoneId;
            if (request.AssociatedTeamId.HasValue) task.AssociatedTeamId = request.AssociatedTeamId;
            if (request.AssigneeId.HasValue) task.AssigneeId = request.AssigneeId;
            if (request.OwnerId.HasValue) task.OwnerId = request.OwnerId;
            if (request.StatusId.HasValue)
            {
                task.PreviousStatusId = task.StatusId;
                task.StatusId = request.StatusId;
            }
            if (request.PriorityId.HasValue) task.PriorityId = request.PriorityId;
            if (request.Description != null) task.Description = request.Description;
            if (request.Tags != null) task.Tags = request.Tags;
            if (request.StartDate.HasValue) task.StartDate = request.StartDate;
            if (request.DueDate.HasValue) task.DueDate = request.DueDate;
            if (request.CompletionDate.HasValue) task.CompletionDate = request.CompletionDate;
            if (request.Duration.HasValue) task.Duration = request.Duration;
            if (request.CompletionPercentage.HasValue) task.CompletionPercentage = request.CompletionPercentage.Value;
            if (request.EstimatedHours.HasValue) task.EstimatedHours = request.EstimatedHours;
            if (request.WorkHours.HasValue) task.WorkHours = request.WorkHours;
            if (request.BillingType != null) task.BillingType = request.BillingType;

            var ownerUsers = await ResolvePeopleAsync(request.OwnerIds, request.OwnerEmails);
            if (ownerUsers != null)
            {
                task.Owners.Clear();
                foreach (var o in ownerUsers) task.Owners.Add(o);
                if (!request.OwnerId.HasValue) task.OwnerId = ownerUsers.FirstOrDefault()?.Id;
            }
            var assigneeUsers = await ResolvePeopleAsync(request.AssigneeIds, request.AssigneeEmails);
            if (assigneeUsers != null)
            {
                task.Assignees.Clear();
                foreach (var a in assigneeUsers) task.Assignees.Add(a);
                if (!request.AssigneeId.HasValue) task.AssigneeId = assigneeUsers.FirstOrDefault()?.Id;
            }

            // Moving a parent to another task list / milestone moves its sub-tasks with it.
            if (task.ParentTaskId == null && (request.TaskListId.HasValue || request.MilestoneId.HasValue))
            {
                var subs = await _context.Tasks.Where(t => t.ParentTaskId == task.Id).ToListAsync();
                foreach (var s in subs) { s.TaskListId = task.TaskListId; s.MilestoneId = task.MilestoneId; }
            }

            await _context.SaveChangesAsync();
            var stats = await StatsForAsync([task.Id]);
            return MapToTaskResponse(task, stats.GetValueOrDefault(task.Id));
        }, nameof(UpdateTaskAsync));
    }

    public async Task<bool> DeleteTaskAsync(int taskId, string actorId)
    {
        return await ExecuteAsync(async () =>
        {
            var task = await _context.Tasks.ScopeTasks(_scope).FirstOrDefaultAsync(t => t.Id == taskId);
            if (task == null) return false;
            task.IsDeleted = true;
            // A parent's sub-tasks go with it (they have no meaning on their own).
            var children = await _context.Tasks.Where(t => t.ParentTaskId == taskId).ToListAsync();
            foreach (var c in children) c.IsDeleted = true;
            await _context.SaveChangesAsync();
            return true;
        }, nameof(DeleteTaskAsync));
    }

    private static MasterLookupResponse? MapMasterLookup(MasterLookup? lookup) => lookup == null
        ? null
        : new MasterLookupResponse(lookup.Id, lookup.Category, lookup.Value, lookup.Label, lookup.Color, lookup.Icon, lookup.OrderIndex, lookup.IsActive);

    private static UserResponseBaseDto? MapUserBase(User? user) => user == null
        ? null
        : new UserResponseBaseDto(user.Id, user.PublicId, user.Email, user.Username, user.FirstName, user.LastName, user.DisplayName, user.IsExternal, user.IsSynced);

    private static TaskResponse MapToTaskResponse(TaskEntity t, SubtaskStats? stats = null) => new(
        t.Id, t.PublicId, t.TaskName, t.Description,
        t.ProjectId, t.TaskListId, t.MilestoneId, t.AssociatedTeamId,
        t.AssigneeId, MapUserBase(t.Assignee),
        t.CreatedById, t.OwnerId,
        t.StatusId, t.PriorityId, MapMasterLookup(t.StatusMaster), MapMasterLookup(t.PriorityMaster),
        t.Tags, t.StartDate, t.DueDate, t.CompletionDate, t.Duration, t.CompletionPercentage,
        t.EstimatedHours, t.WorkHours, t.CachedTimelogTotal, t.BillingType,
        t.Owners?.Select(MapUserBase).Where(x => x != null).Select(x => x!) ?? Enumerable.Empty<UserResponseBaseDto>(),
        t.Assignees?.Select(MapUserBase).Where(x => x != null).Select(x => x!) ?? Enumerable.Empty<UserResponseBaseDto>(),
        t.CreatedAt, t.UpdatedAt,
        t.ParentTaskId, stats?.Count ?? 0, stats?.Done ?? 0, stats?.Hours ?? 0m,
        t.Project == null ? null : new TaskProjectRef(t.Project.Id, t.Project.ProjectName),
        t.TaskList == null ? null : new TaskTaskListRef(t.TaskList.Id, t.TaskList.Name),
        t.Milestone == null ? null : new TaskMilestoneRef(t.Milestone.Id, t.Milestone.MilestoneName),
        t.AssociatedTeam == null ? null : new TaskTeamRef(t.AssociatedTeam.Id, t.AssociatedTeam.Name)
    );
}

public class TaskListService : BaseService<TaskListService>, ITaskListService
{
    private readonly IApplicationDbContext _context;
    private readonly IAccessScope _scope;

    public TaskListService(ILogger<TaskListService> logger, IApplicationDbContext context, IAccessScope scope) : base(logger)
    {
        _context = context;
        _scope = scope;
    }

    public async Task<TaskListResponse> CreateTaskListAsync(CreateTaskListRequest request, string actorId)
    {
        return await ExecuteAsync(async () =>
        {
            var errors = new List<string>();
            if (request.ProjectId <= 0) errors.Add(AppConstants.TaskListProjectRequiredMessage);
            else if (!await _context.Projects.AnyAsync(p => p.Id == request.ProjectId))
                errors.Add(AppConstants.TaskListProjectNotFoundMessage);
            if (string.IsNullOrWhiteSpace(request.Name)) errors.Add(AppConstants.TaskListNameRequiredMessage);
            if (request.ProjectId > 0 && request.MilestoneId.HasValue
                && !await _context.Milestones.AnyAsync(m => m.Id == request.MilestoneId && m.ProjectId == request.ProjectId))
                errors.Add(AppConstants.TaskListMilestoneMismatchMessage);
            if (errors.Count > 0) throw new RequestValidationException(errors);

            await _context.EnsureProjectAccessAsync(_scope, request.ProjectId);
            var taskList = new PMS.Domain.Entities.TaskList
            {
                ProjectId = request.ProjectId,
                MilestoneId = request.MilestoneId,
                Name = request.Name.Trim(),
                Description = request.Description,
            };
            _context.TaskLists.Add(taskList);
            await _context.SaveChangesAsync();
            return MapToTaskListResponse(taskList, 0);
        }, nameof(CreateTaskListAsync));
    }

    public async Task<IEnumerable<TaskListResponse>> GetTaskListsAsync(int? projectId, string? search = null)
    {
        return await ExecuteAsync(async () =>
        {
            var queryable = _context.TaskLists.ScopeTaskLists(_scope).Include(tl => tl.Tasks).AsQueryable();
            if (projectId.HasValue) queryable = queryable.Where(tl => tl.ProjectId == projectId);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.ToLower();
                queryable = queryable.Where(tl => tl.Name.ToLower().Contains(term));
            }
            var items = await queryable.OrderBy(tl => tl.Id).ToListAsync();
            return items.Select(tl => MapToTaskListResponse(tl, tl.Tasks?.Count ?? 0));
        }, nameof(GetTaskListsAsync));
    }

    public async Task<TaskListPagedResponse> GetTaskListPageAsync(int? projectId, int? milestoneId, string? search, int skip, int limit, string? sort)
    {
        return await ExecuteAsync(async () =>
        {
            var query = _context.TaskLists.ScopeTaskLists(_scope);
            if (projectId.HasValue) query = query.Where(tl => tl.ProjectId == projectId);
            if (milestoneId.HasValue) query = query.Where(tl => tl.MilestoneId == milestoneId);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var term = search.Trim().ToLower();
                query = query.Where(tl => tl.Name.ToLower().Contains(term) || tl.Project.ProjectName.ToLower().Contains(term));
            }
            var total = await query.CountAsync();
            var items = await ListSort.Apply(query, sort, ListSort.TaskLists, tl => tl.Id)
                .Skip(skip).Take(limit)
                .Select(tl => new TaskListRowResponse(
                    tl.Id, tl.ProjectId, tl.Project.ProjectName, tl.MilestoneId,
                    tl.Milestone != null ? tl.Milestone.MilestoneName : null,
                    tl.Name, tl.Description, tl.Tasks.Count, tl.CreatedAt, tl.UpdatedAt))
                .ToListAsync();
            return new TaskListPagedResponse(items, total);
        }, nameof(GetTaskListPageAsync));
    }

    public async Task<TaskListResponse?> GetTaskListByIdAsync(int taskListId)
    {
        return await ExecuteAsync(async () =>
        {
            var taskList = await _context.TaskLists.ScopeTaskLists(_scope).Include(tl => tl.Tasks).FirstOrDefaultAsync(tl => tl.Id == taskListId);
            return taskList == null ? null : MapToTaskListResponse(taskList, taskList.Tasks?.Count ?? 0);
        }, nameof(GetTaskListByIdAsync));
    }

    public async Task<TaskListResponse?> UpdateTaskListAsync(int taskListId, TaskListUpdateRequest request, string actorId)
    {
        return await ExecuteAsync(async () =>
        {
            var taskList = await _context.TaskLists.ScopeTaskLists(_scope).Include(tl => tl.Tasks).FirstOrDefaultAsync(tl => tl.Id == taskListId);
            if (taskList == null) return null;

            var errors = new List<string>();
            if (request.Name != null && string.IsNullOrWhiteSpace(request.Name)) errors.Add(AppConstants.TaskListNameRequiredMessage);
            if (request.MilestoneId.HasValue
                && !await _context.Milestones.AnyAsync(m => m.Id == request.MilestoneId && m.ProjectId == taskList.ProjectId))
                errors.Add(AppConstants.TaskListMilestoneMismatchMessage);
            if (errors.Count > 0) throw new RequestValidationException(errors);

            if (request.Name != null) taskList.Name = request.Name.Trim();
            if (request.MilestoneId.HasValue) taskList.MilestoneId = request.MilestoneId;
            if (request.Description != null) taskList.Description = request.Description;

            await _context.SaveChangesAsync();
            return MapToTaskListResponse(taskList, taskList.Tasks?.Count ?? 0);
        }, nameof(UpdateTaskListAsync));
    }

    public async Task<bool> DeleteTaskListAsync(int taskListId, string actorId)
    {
        return await ExecuteAsync(async () =>
        {
            var taskList = await _context.TaskLists.ScopeTaskLists(_scope).FirstOrDefaultAsync(tl => tl.Id == taskListId);
            if (taskList == null) return false;
            // Deleting a list used to hide only the list and leave its tasks pointing at it. Refuse instead.
            var taskCount = await _context.Tasks.CountAsync(t => t.TaskListId == taskListId);
            if (taskCount > 0) throw new ConflictException(string.Format(AppConstants.TaskListHasTasksMessage, taskCount));
            taskList.IsDeleted = true;
            await _context.SaveChangesAsync();
            return true;
        }, nameof(DeleteTaskListAsync));
    }

    private static TaskListResponse MapToTaskListResponse(PMS.Domain.Entities.TaskList tl, int taskCount) => new(
        tl.Id, tl.ProjectId, tl.MilestoneId, tl.Name, tl.Description, taskCount, tl.CreatedAt, tl.UpdatedAt
    );
}
