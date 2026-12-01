using PMS.Domain.Common;

namespace PMS.Domain.Entities;

/// <summary>
/// One assistant conversation for a user. Messages are appended; clearing the session removes them.
/// </summary>
public class AssistantSession : BaseEntity
{
    public int UserId { get; set; }
    public User User { get; set; } = null!;

    public DateTime CreatedAt { get; set; }
    public DateTime LastActivityAt { get; set; }

    public ICollection<AssistantMessage> Messages { get; set; } = new List<AssistantMessage>();
    public ICollection<AssistantPendingOperation> PendingOperations { get; set; } = new List<AssistantPendingOperation>();
}
