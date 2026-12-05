namespace PMS.Application.DTOs.Assistant;

/// <summary>
/// One trimmed row. Fields a caller does not use stay null. No credentials, tokens, or hashes.
/// </summary>
public sealed class AssistantToolItem
{
    public int? Id { get; init; }
    public string? PublicId { get; init; }
    public string? Name { get; init; }
    public string? Email { get; init; }
    public string? Role { get; init; }
    public int? ProjectId { get; init; }
    public int? StatusId { get; init; }
    public int? PriorityId { get; init; }
    public int? PersonId { get; init; }
    public decimal? Hours { get; init; }
    public string? Key { get; init; }
    public string? Level { get; init; }
    public bool? IsAdmin { get; init; }
}
