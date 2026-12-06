using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using PMS.Domain.Constants;
using PMS.Mcp.Tools;

namespace PMS.Mcp;

public static class McpHostExtensions
{
    public static IServiceCollection AddPmsMcpServer(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<McpRequestContext>();
        services.AddTransient<McpNoDeleteHttpHandler>();
        services.AddHttpClient(AppConstants.McpInternalHttpClientName)
            .AddHttpMessageHandler<McpNoDeleteHttpHandler>();
        services.AddMcpServer()
            .WithHttpTransport()
            .WithToolsFromAssembly(typeof(HealthTools).Assembly);
        return services;
    }

    public static IEndpointConventionBuilder MapPmsMcp(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapMcp(AppConstants.McpPath);
}
