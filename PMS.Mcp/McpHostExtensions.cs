using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;
using PMS.Domain.Constants;
using PMS.Mcp.Tools;

namespace PMS.Mcp;

public static class McpHostExtensions
{
    /// <summary>
    /// The tool classes the server registers. <see cref="WriteProbeTools"/> exists to exercise the write-safety
    /// limits in tests, so it is left out of Production.
    /// </summary>
    public static IReadOnlyList<Type> ToolTypes(bool exposeTestTools) =>
        typeof(HealthTools).Assembly.GetTypes()
            .Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() != null)
            .Where(t => exposeTestTools || t != typeof(WriteProbeTools))
            .ToList();

    public static IServiceCollection AddPmsMcpServer(this IServiceCollection services, bool exposeTestTools = false)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<McpRequestContext>();
        services.AddTransient<McpNoDeleteHttpHandler>();
        services.AddHttpClient(AppConstants.McpInternalHttpClientName)
            .AddHttpMessageHandler<McpNoDeleteHttpHandler>();
        services.AddMcpServer()
            .WithHttpTransport()
            .WithRequestFilters(f => f.AddCallToolFilter(McpAccessFilter.Create))
            .WithTools((IEnumerable<Type>)ToolTypes(exposeTestTools)); // cast: a list would bind to WithTools<T>(target) and register no tools
        return services;
    }

    public static IEndpointConventionBuilder MapPmsMcp(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapMcp(AppConstants.McpPath);
}
