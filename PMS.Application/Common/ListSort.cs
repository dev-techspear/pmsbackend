using System.Linq.Expressions;
using PMS.Domain.Constants;
using PMS.Domain.Entities;
using TaskEntity = PMS.Domain.Entities.Task;

namespace PMS.Application.Common;

public sealed record SortTerm(string Field, bool Descending);

/// <summary>
/// Server-side sorting for list endpoints: <c>?sort=field:asc,other:desc</c>. Each resource has an allowlist mapping
/// the field name the screen uses (the JSON field) to the database expression. Sorting is applied in the database,
/// after the access scope, with the id as the last key so pages are stable.
/// </summary>
public static class ListSort
{
    public static readonly IReadOnlyDictionary<string, LambdaExpression> Projects = Map<Project>(new()
    {
        ["public_id"] = (Expression<Func<Project, string>>)(p => p.PublicId),
        ["project_name"] = (Expression<Func<Project, string>>)(p => p.ProjectName),
        ["client_name"] = (Expression<Func<Project, string?>>)(p => p.ClientName),
        ["owner"] = (Expression<Func<Project, string?>>)(p => p.Owner != null ? p.Owner.FirstName : null),
        ["status"] = (Expression<Func<Project, int?>>)(p => p.StatusMaster != null ? p.StatusMaster.OrderIndex : null),
        ["priority"] = (Expression<Func<Project, int?>>)(p => p.PriorityMaster != null ? p.PriorityMaster.OrderIndex : null),
        ["expected_start_date"] = (Expression<Func<Project, DateTime?>>)(p => p.ExpectedStartDate),
        ["expected_end_date"] = (Expression<Func<Project, DateTime?>>)(p => p.ExpectedEndDate),
        ["tags"] = (Expression<Func<Project, string?>>)(p => p.Tags),
        ["created_at"] = (Expression<Func<Project, DateTime>>)(p => p.CreatedAt),
    });

    public static readonly IReadOnlyDictionary<string, LambdaExpression> Tasks = Map<TaskEntity>(new()
    {
        ["public_id"] = (Expression<Func<TaskEntity, string>>)(t => t.PublicId),
        ["task_name"] = (Expression<Func<TaskEntity, string>>)(t => t.TaskName),
        ["duration"] = (Expression<Func<TaskEntity, int?>>)(t => t.Duration),
        ["priority"] = (Expression<Func<TaskEntity, int?>>)(t => t.PriorityMaster != null ? t.PriorityMaster.OrderIndex : null),
        ["owner"] = (Expression<Func<TaskEntity, string?>>)(t => t.SingleOwner != null ? t.SingleOwner.FirstName : null),
        ["status"] = (Expression<Func<TaskEntity, int?>>)(t => t.StatusMaster != null ? t.StatusMaster.OrderIndex : null),
        ["tags"] = (Expression<Func<TaskEntity, string?>>)(t => t.Tags),
        ["start_date"] = (Expression<Func<TaskEntity, DateTime?>>)(t => t.StartDate),
        ["due_date"] = (Expression<Func<TaskEntity, DateTime?>>)(t => t.DueDate),
        ["estimated_hours"] = (Expression<Func<TaskEntity, decimal?>>)(t => t.EstimatedHours),
        ["cached_timelog_total"] = (Expression<Func<TaskEntity, decimal>>)(t => t.CachedTimelogTotal),
        ["difference"] = (Expression<Func<TaskEntity, decimal>>)(t => (t.EstimatedHours ?? 0m) - t.CachedTimelogTotal),
        ["billing_type"] = (Expression<Func<TaskEntity, string>>)(t => t.BillingType),
        ["completion_percentage"] = (Expression<Func<TaskEntity, int>>)(t => t.CompletionPercentage),
        ["created_at"] = (Expression<Func<TaskEntity, DateTime>>)(t => t.CreatedAt),
    });

    public static readonly IReadOnlyDictionary<string, LambdaExpression> Issues = Map<Issue>(new()
    {
        ["public_id"] = (Expression<Func<Issue, string>>)(i => i.PublicId),
        ["bug_name"] = (Expression<Func<Issue, string>>)(i => i.BugName),
        ["reporter"] = (Expression<Func<Issue, string?>>)(i => i.Reporter != null ? i.Reporter.FirstName : null),
        ["assignee"] = (Expression<Func<Issue, string?>>)(i => i.Assignee != null ? i.Assignee.FirstName : null),
        ["project"] = (Expression<Func<Issue, string?>>)(i => i.Project != null ? i.Project.ProjectName : null),
        ["status"] = (Expression<Func<Issue, int?>>)(i => i.StatusMaster != null ? i.StatusMaster.OrderIndex : null),
        ["severity"] = (Expression<Func<Issue, int?>>)(i => i.SeverityMaster != null ? i.SeverityMaster.OrderIndex : null),
        ["priority"] = (Expression<Func<Issue, int?>>)(i => i.PriorityMaster != null ? i.PriorityMaster.OrderIndex : null),
        ["tags"] = (Expression<Func<Issue, string?>>)(i => i.Tags),
        ["due_date"] = (Expression<Func<Issue, DateTime?>>)(i => i.DueDate),
        ["created_at"] = (Expression<Func<Issue, DateTime>>)(i => i.CreatedAt),
    });

    public static readonly IReadOnlyDictionary<string, LambdaExpression> TaskLists = Map<TaskList>(new()
    {
        ["name"] = (Expression<Func<TaskList, string>>)(t => t.Name),
        ["project"] = (Expression<Func<TaskList, string>>)(t => t.Project.ProjectName),
        ["milestone"] = (Expression<Func<TaskList, string?>>)(t => t.Milestone != null ? t.Milestone.MilestoneName : null),
        ["task_count"] = (Expression<Func<TaskList, int>>)(t => t.Tasks.Count),
        ["created_at"] = (Expression<Func<TaskList, DateTime>>)(t => t.CreatedAt),
        ["updated_at"] = (Expression<Func<TaskList, DateTime?>>)(t => t.UpdatedAt),
    });

    private static IReadOnlyDictionary<string, LambdaExpression> Map<T>(Dictionary<string, LambdaExpression> map) =>
        new Dictionary<string, LambdaExpression>(map, StringComparer.Ordinal);

    /// <summary>Parses "a:asc,b:desc" against an allowlist. Returns the problems found (empty when valid).</summary>
    public static IReadOnlyList<string> Validate(string? sort, IReadOnlyDictionary<string, LambdaExpression> allowed)
    {
        var errors = new List<string>();
        foreach (var raw in Split(sort))
        {
            var parts = raw.Split(':');
            var field = parts[0].Trim();
            if (!allowed.ContainsKey(field))
                errors.Add($"{AppConstants.ListSortUnknownFieldMessage} '{field}'. Allowed: {string.Join(", ", allowed.Keys.OrderBy(k => k, StringComparer.Ordinal))}.");
            if (parts.Length > 2 || (parts.Length == 2 && !IsDirection(parts[1])))
                errors.Add($"{AppConstants.ListSortBadDirectionMessage} '{raw}'.");
        }
        return errors;
    }

    /// <summary>Applies the sort (after Validate). No sort keeps the old default: newest id first.</summary>
    public static IQueryable<T> Apply<T>(IQueryable<T> query, string? sort, IReadOnlyDictionary<string, LambdaExpression> allowed,
        Expression<Func<T, int>> id)
    {
        var terms = Split(sort).Select(raw =>
        {
            var parts = raw.Split(':');
            return new SortTerm(parts[0].Trim(), parts.Length == 2 && parts[1].Trim().Equals(AppConstants.ListSortDescending, StringComparison.OrdinalIgnoreCase));
        }).Where(t => allowed.ContainsKey(t.Field)).ToList();

        if (terms.Count == 0) return query.Provider.CreateQuery<T>(Call("OrderByDescending", query.Expression, id));

        var expression = query.Expression;
        for (var i = 0; i < terms.Count; i++)
        {
            var method = (i == 0 ? "OrderBy" : "ThenBy") + (terms[i].Descending ? "Descending" : "");
            expression = Call(method, expression, allowed[terms[i].Field]);
        }
        // Tie-breaker in the same direction as the first key, so equal values page in a stable order.
        expression = Call(terms[0].Descending ? "ThenByDescending" : "ThenBy", expression, id);
        return query.Provider.CreateQuery<T>(expression);
    }

    private static Expression Call(string method, Expression source, LambdaExpression key) =>
        Expression.Call(typeof(Queryable), method, [key.Parameters[0].Type, key.ReturnType], source, Expression.Quote(key));

    private static bool IsDirection(string d) =>
        d.Trim().Equals(AppConstants.ListSortAscending, StringComparison.OrdinalIgnoreCase)
        || d.Trim().Equals(AppConstants.ListSortDescending, StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<string> Split(string? sort) =>
        (sort ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
