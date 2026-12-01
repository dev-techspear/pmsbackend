using Microsoft.Extensions.Options;
using PMS.Application.Common;
using PMS.Domain.Constants;

namespace PMS.API.Security;

/// <summary>
/// When the assistant is switched off, its routes answer 404 and the host does not need an API key.
/// </summary>
public static class AssistantFeatureGate
{
    public static async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        var options = context.RequestServices.GetRequiredService<IOptions<AssistantOptions>>().Value;
        if (!options.Enabled && context.Request.Path.StartsWithSegments(AppConstants.AssistantApiPrefix))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        await next(context);
    }
}
