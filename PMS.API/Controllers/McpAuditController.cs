using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PMS.Application.Services.Interfaces;

namespace PMS.API.Controllers;

[Route("api/v1/mcp/audit")]
[Authorize]
public class McpAuditController : BaseController
{
    private readonly IMcpAuditService _audit;

    public McpAuditController(IMcpAuditService audit) => _audit = audit;

    [HttpGet]
    public async Task<IActionResult> List(
        [FromQuery] int? tokenId,
        [FromQuery] int skip = 0,
        [FromQuery] int limit = 25,
        CancellationToken cancellationToken = default)
    {
        var rows = await _audit.ListAsync(tokenId, skip, limit, cancellationToken);
        var payload = rows.Select(r => new
        {
            r.Id,
            r.TokenId,
            r.UserId,
            r.ToolName,
            r.ArgumentsRedacted,
            r.Outcome,
            r.DurationMs,
            r.CreatedAt,
        });
        return OkResult(payload);
    }
}
