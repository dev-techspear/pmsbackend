using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;

namespace PMS.API.Controllers;

/// <summary>
/// Personal access tokens for the MCP endpoint. Create returns the plaintext once; list never does.
/// </summary>
[Route("api/v1/mcp/tokens")]
[Authorize]
public class McpTokensController : BaseController
{
    private readonly IPersonalAccessTokenService _tokens;

    public McpTokensController(IPersonalAccessTokenService tokens) => _tokens = tokens;

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        var userId = int.Parse(CurrentUserId);
        return OkResult(await _tokens.ListAsync(userId, cancellationToken));
    }

    public sealed record CreateBody(string? Name, string[]? Scopes, int? ExpiresInDays);

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateBody body, CancellationToken cancellationToken)
    {
        try
        {
            var userId = int.Parse(CurrentUserId);
            var scopes = body.Scopes is { Length: > 0 }
                ? body.Scopes
                : [AppConstants.McpScopeRead]; // read-only unless the caller asks for write
            var created = await _tokens.CreateAsync(userId, body.Name ?? "", scopes, body.ExpiresInDays, cancellationToken);
            return CreatedResult(created);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequestResult(ex.Message);
        }
    }

    [HttpPost("{id:int}/revoke")]
    public async Task<IActionResult> Revoke(int id, CancellationToken cancellationToken)
    {
        var userId = int.Parse(CurrentUserId);
        var ok = await _tokens.RevokeAsync(userId, id, cancellationToken);
        return ok ? OkResult(new { revoked = true }) : NotFoundResult(AppConstants.McpTokenNotFoundMessage);
    }
}
