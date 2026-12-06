using PMS.Domain.Common;

namespace PMS.Domain.Entities;

/// <summary>
/// A personal access token for the MCP endpoint. Only the SHA-256 hash and a short visible prefix
/// are stored; the plaintext is shown once at creation.
/// </summary>
public class PersonalAccessToken : BaseEntity
{
    public int UserId { get; set; }
    public User User { get; set; } = null!;

    public required string TokenHash { get; set; }
    public required string Prefix { get; set; }
    public required string Name { get; set; }
    public required string Scopes { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? LastUsedAt { get; set; }
    public DateTime? RevokedAt { get; set; }

    public ICollection<McpAuditLog> AuditLogs { get; set; } = new List<McpAuditLog>();
    public ICollection<McpUsageDaily> UsageDaily { get; set; } = new List<McpUsageDaily>();
    public ICollection<McpIdempotencyKey> IdempotencyKeys { get; set; } = new List<McpIdempotencyKey>();
}
