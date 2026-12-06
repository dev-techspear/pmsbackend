using PMS.Domain.Common;

namespace PMS.Domain.Entities;

/// <summary>
/// A create-form the user has submitted and not yet confirmed. Confirming consumes it; it is never edited.
/// </summary>
public class AssistantPendingOperation : BaseEntity
{
    public int SessionId { get; set; }
    public AssistantSession Session { get; set; } = null!;

    public int UserId { get; set; }
    public User User { get; set; } = null!;

    public required string FormType { get; set; }
    public required string PayloadJson { get; set; }

    /// <summary>Set when confirm succeeds so a second confirm returns the same result.</summary>
    public string? ResultJson { get; set; }

    public DateTime ExpiresAt { get; set; }
    public DateTime? ConsumedAt { get; set; }
    public DateTime CreatedAt { get; set; }
}
