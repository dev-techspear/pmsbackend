using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using PMS.Application.Common;
using PMS.Domain.Constants;

namespace PMS.API.Security;

/// <summary>
/// When the caller authenticated with an MCP PAT that has only the read scope, refuse non-GET/HEAD.
/// </summary>
public sealed class McpPatScopeFilter : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var user = context.HttpContext.User;
        if (user.Identity?.AuthenticationType == McpPatAuthenticationHandler.SchemeName)
        {
            var scopes = user.FindAll(McpPatAuthenticationHandler.ScopeClaim).Select(c => c.Value).ToHashSet(StringComparer.Ordinal);
            var method = context.HttpContext.Request.Method;
            var isRead = HttpMethods.IsGet(method) || HttpMethods.IsHead(method);
            if (!isRead && !scopes.Contains(AppConstants.McpScopeWrite))
            {
                context.Result = new ObjectResult(ApiResponse<object>.Fail(AppConstants.McpTokenReadOnlyMessage))
                {
                    StatusCode = StatusCodes.Status403Forbidden,
                };
                return;
            }
        }

        await next();
    }
}
