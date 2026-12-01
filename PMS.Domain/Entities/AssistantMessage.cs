using PMS.Domain.Common;

namespace PMS.Domain.Entities;

/// <summary>
/// One turn in an assistant session. Rows are appended or removed with the session, never edited.
/// </summary>
public class AssistantMessage : BaseEntity
{
    public int SessionId { get; set; }
    public AssistantSession Session { get; set; } = null!;

    /// <summary><see cref="PMS.Domain.Constants.AppConstants.AssistantRoleUser"/> or <see cref="PMS.Domain.Constants.AppConstants.AssistantRoleAssistant"/>.</summary>
    public required string Role { get; set; }

    public required string Content { get; set; }

    /// <summary>Null on a user turn. Otherwise a response-type constant.</summary>
    public string? ResponseType { get; set; }

    public string? DataJson { get; set; }

    public DateTime CreatedAt { get; set; }
}
