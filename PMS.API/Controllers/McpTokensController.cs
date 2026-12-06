using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace PMS.API.Controllers;

/// <summary>
/// Personal access tokens for the MCP endpoint. This list stub exists so the mcp-use gate has a
/// real route; create, list and revoke land in BD020.
/// </summary>
[Route("api/v1/mcp/tokens")]
[Authorize]
public class McpTokensController : BaseController
{
    [HttpGet]
    public IActionResult List() => OkResult(Array.Empty<object>());
}
