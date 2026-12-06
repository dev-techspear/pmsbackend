using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Server;
using PMS.Domain.Constants;
using PMS.Mcp.Tools;

namespace PMS.Mcp;

public static class McpHostExtensions
{
    public static IServiceCollection AddPmsMcpServer(this IServiceCollection services)
    {
        services.AddMcpServer()
            .WithHttpTransport()
            .WithToolsFromAssembly(typeof(HealthTools).Assembly);
        return services;
    }

    public static IEndpointConventionBuilder MapPmsMcp(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapMcp(AppConstants.McpPath);
}
