using PMS.Domain.Common;

namespace PMS.Domain.Entities;

/// <summary>
/// Per-token daily write counter for the MCP write cap.
/// </summary>
public class McpUsageDaily : BaseEntity
{
    public int TokenId { get; set; }
    public PersonalAccessToken Token { get; set; } = null!;

    public DateOnly UsageDate { get; set; }
    public int WriteCount { get; set; }
}
