namespace PMS.Application.DTOs.Assistant;

public sealed class AssistantToolResult
{
    public bool IsError { get; init; }
    public string? Error { get; init; }
    public string? Kind { get; init; }
    public bool HasMore { get; init; }
    public IReadOnlyList<AssistantToolItem> Items { get; init; } = [];

    public static AssistantToolResult Fail(string error) => new() { IsError = true, Error = error };

    public static AssistantToolResult Ok(string? kind, IReadOnlyList<AssistantToolItem> items, bool hasMore) =>
        new() { Kind = kind, Items = items, HasMore = hasMore };
}
