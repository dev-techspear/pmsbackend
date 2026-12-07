using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using PMS.Application.Common;
using PMS.Application.DTOs.Responses;

namespace PMS.API.Security;

/// <summary>Maps expected business failures thrown by services to 400 / 409 in the standard envelope.</summary>
public class DomainExceptionFilter : IExceptionFilter
{
    public void OnException(ExceptionContext context)
    {
        switch (context.Exception)
        {
            case RequestValidationException v:
                context.Result = new BadRequestObjectResult(ApiResponse<object>.Fail("Validation failed.", v.Errors));
                context.ExceptionHandled = true;
                break;
            case ConflictException c:
                context.Result = new ConflictObjectResult(ApiResponse<object>.Fail(c.Message));
                context.ExceptionHandled = true;
                break;
        }
    }
}
