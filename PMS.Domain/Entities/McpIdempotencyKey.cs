using PMS.Domain.Common;

namespace PMS.Domain.Entities;

/// <summary>
/// Stored result of an MCP write keyed by token and client idempotency key so retries write once.
/// </summary>
public class McpIdempotencyKey : BaseEntity
{
    public int TokenId { get; set; }
    public PersonalAccessToken Token { get; set; } = null!;

    public required string Key { get; set; }
    public required string ResultPayload { get; set; }
    public DateTime CreatedAt { get; set; }
}
