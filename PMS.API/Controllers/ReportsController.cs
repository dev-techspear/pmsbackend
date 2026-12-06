using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PMS.Application.Services.Interfaces;

namespace PMS.API.Controllers;

[Route("api/v1/reports")]
[Authorize]
public class ReportsController : BaseController
{
    private readonly IDashboardService _dashboard;

    public ReportsController(IDashboardService dashboard) => _dashboard = dashboard;

    /// <summary>Home dashboard counts over everything the caller can see.</summary>
    [HttpGet("summary")]
    public async Task<IActionResult> Summary(CancellationToken cancellationToken) =>
        OkResult(await _dashboard.GetSummaryAsync(cancellationToken));
}
