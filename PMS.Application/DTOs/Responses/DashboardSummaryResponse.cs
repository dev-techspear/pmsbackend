namespace PMS.Application.DTOs.Responses;

/// <summary>One count per status/severity name (the lookup's label, or "No status").</summary>
public sealed record DashboardCount(string Name, int Count);

public sealed record DashboardProjectProgress(int ProjectId, string Name, int Total, int Completed);

/// <summary>
/// Everything the home dashboard shows, counted in the database over every row the caller may see (the same
/// access scope as the list screens), never from a first page of results.
/// </summary>
public sealed record DashboardSummaryResponse(
    int TotalProjects,
    int ActiveProjects,
    int TotalTasks,
    int CompletedTasks,
    int CancelledTasks,
    int CompletionRate,
    int TotalIssues,
    int OpenIssues,
    decimal TotalHoursLogged,
    IReadOnlyList<DashboardCount> TaskStatusCounts,
    IReadOnlyList<DashboardCount> ProjectStatusCounts,
    IReadOnlyList<DashboardCount> OpenIssueSeverityCounts,
    IReadOnlyList<DashboardProjectProgress> ProjectTaskProgress);
