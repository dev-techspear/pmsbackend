namespace PMS.Application.DTOs.Responses;

// Note: deliberately NOT named `TaskListResponse` for a paged collection of Tasks — the
// source Python schemas reuse that name for two different things (a `Task` page AND the
// `TaskList` bucket entity) via module-scoped imports, which C# can't shadow the same way.
// `TaskResponse` = one task. `TaskPagedResponseDto` = a page of tasks.
// `TaskListResponse` = the `TaskList` bucket entity (see below).
public record TaskResponse(
    int Id,
    string PublicId,
    string TaskName,
    string? Description,
    int? ProjectId,
    int? TaskListId,
    int? MilestoneId,
    int? AssociatedTeamId,
    int? AssigneeId,
    UserResponseBaseDto? Assignee,
    int? CreatedById,
    int? OwnerId,
    int? StatusId,
    int? PriorityId,
    MasterLookupResponse? StatusMaster,
    MasterLookupResponse? PriorityMaster,
    string? Tags,
    DateTime? StartDate,
    DateTime? DueDate,
    DateTime? CompletionDate,
    int? Duration,
    int CompletionPercentage,
    decimal? EstimatedHours,
    decimal? WorkHours,
    decimal CachedTimelogTotal,
    string BillingType,
    IEnumerable<UserResponseBaseDto> Owners,
    IEnumerable<UserResponseBaseDto> Assignees,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    int? ParentTaskId = null,
    int SubtaskCount = 0,
    int SubtasksDone = 0,
    decimal SubtasksHours = 0m,
    // Named references the screens show in dropdowns and tables (they read project.project_name,
    // task_list.name, milestone.milestone_name, associated_team.name). Without them a dropdown
    // can only print the raw id.
    TaskProjectRef? Project = null,
    TaskTaskListRef? TaskList = null,
    TaskMilestoneRef? Milestone = null,
    TaskTeamRef? AssociatedTeam = null
);

public record TaskProjectRef(int Id, string ProjectName);
public record TaskTaskListRef(int Id, string Name);
public record TaskMilestoneRef(int Id, string MilestoneName);
public record TaskTeamRef(int Id, string Name);

public record TaskPagedResponseDto(
    int Total,
    IEnumerable<TaskResponse> Items,
    PaginationMeta? Pagination = null
);

/// <summary>One row of the task-list page: names resolved, task count counted in the database.</summary>
public record TaskListRowResponse(
    int Id,
    int ProjectId,
    string ProjectName,
    int? MilestoneId,
    string? MilestoneName,
    string Name,
    string? Description,
    int TaskCount,
    DateTime CreatedAt,
    DateTime? UpdatedAt
);

public record TaskListPagedResponse(
    IEnumerable<TaskListRowResponse> Items,
    int Total,
    PaginationMeta? Pagination = null
);

public record TaskListResponse(
    int Id,
    int ProjectId,
    int? MilestoneId,
    string Name,
    string? Description,
    int TaskCount,
    DateTime CreatedAt,
    DateTime? UpdatedAt
);
