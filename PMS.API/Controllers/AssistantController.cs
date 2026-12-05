using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PMS.Application.Services.Interfaces;

namespace PMS.API.Controllers;

/// <summary>
/// Assistant session history. Chat and forms are added by later tasks.
/// </summary>
[Route("api/v1/assistant")]
[Authorize]
public class AssistantController : BaseController
{
    private readonly IAssistantHistoryService _history;

    public AssistantController(IAssistantHistoryService history)
    {
        _history = history;
    }

    [HttpGet("session")]
    public async Task<IActionResult> GetSession(CancellationToken cancellationToken)
    {
        if (!int.TryParse(CurrentUserId, out var userId))
            return UnauthorizedResult();
        return OkResult(await _history.GetSessionAsync(userId, cancellationToken));
    }

    [HttpDelete("session")]
    public async Task<IActionResult> DeleteSession(CancellationToken cancellationToken)
    {
        if (!int.TryParse(CurrentUserId, out var userId))
            return UnauthorizedResult();
        return OkResult(await _history.ClearSessionAsync(userId, cancellationToken));
    }
}
