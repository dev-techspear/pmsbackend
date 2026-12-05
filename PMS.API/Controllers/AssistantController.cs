using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PMS.Application.Common;
using PMS.Application.DTOs.Requests;
using PMS.Application.Services.Assistant;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;

namespace PMS.API.Controllers;

/// <summary>
/// Assistant chat, session history, and guided create forms (submit / confirm / cancel).
/// </summary>
[Route("api/v1/assistant")]
[Authorize]
public class AssistantController : BaseController
{
    private readonly IAssistantHistoryService _history;
    private readonly IAssistantAgent _agent;

    public AssistantController(IAssistantHistoryService history, IAssistantAgent agent)
    {
        _history = history;
        _agent = agent;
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

    [HttpPost("chat")]
    [EnableRateLimiting(AppConstants.AssistantRateLimitPolicy)]
    public async Task<IActionResult> Chat([FromBody] AssistantChatRequest? request, CancellationToken cancellationToken)
    {
        if (!int.TryParse(CurrentUserId, out var userId))
            return UnauthorizedResult();

        try
        {
            return OkResult(await _agent.ChatAsync(userId, request ?? new AssistantChatRequest(), cancellationToken));
        }
        catch (AssistantValidationException ex)
        {
            return ErrorResult(StatusCodes.Status400BadRequest, AppConstants.ErrorCodeValidationError, ex.Message, ex.Details);
        }
        catch (AssistantForbiddenException ex)
        {
            return ErrorResult(StatusCodes.Status403Forbidden, AppConstants.ErrorCodeForbidden, ex.Message);
        }
        catch (AssistantNotFoundException ex)
        {
            return ErrorResult(StatusCodes.Status404NotFound, AppConstants.ErrorCodeResourceNotFound, ex.Message);
        }
        catch (AssistantProviderException ex)
        {
            return ErrorResult(StatusCodes.Status500InternalServerError, AppConstants.ErrorCodeInternalError, ex.Message);
        }
    }

    private ObjectResult ErrorResult(int status, string code, string message, IReadOnlyList<ApiErrorDetail>? details = null) =>
        new(ApiErrorEnvelope.Of(code, message, details)) { StatusCode = status };
}
