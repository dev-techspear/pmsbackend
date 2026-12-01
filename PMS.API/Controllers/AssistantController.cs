using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace PMS.API.Controllers;

/// <summary>
/// The assistant API. This action exists so the assistant-use gate has a real route;
/// session history and chat replace the body in later tasks.
/// </summary>
[Route("api/v1/assistant")]
[Authorize]
public class AssistantController : BaseController
{
    [HttpGet("session")]
    public IActionResult GetSession() => OkResult(new { });
}
