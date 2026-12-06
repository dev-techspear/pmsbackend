using PMS.Domain.Common;

namespace PMS.Domain.Entities;

/// <summary>
/// One MCP tool call. Arguments are stored redacted; secrets must never appear here.
/// </summary>
public class McpAuditLog : BaseEntity
{
    public int TokenId { get; set; }
    public PersonalAccessToken Token { get; set; } = null!;

    public int UserId { get; set; }
    public User User { get; set; } = null!;

    public required string ToolName { get; set; }
    public string? ArgumentsRedacted { get; set; }
    public required string Outcome { get; set; }
    public int DurationMs { get; set; }
    public DateTime CreatedAt { get; set; }
}
