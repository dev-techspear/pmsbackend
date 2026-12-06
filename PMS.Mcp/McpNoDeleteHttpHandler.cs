using PMS.Domain.Constants;

namespace PMS.Mcp;

/// <summary>
/// Second no-delete layer: any HttpClient used by MCP tooling must refuse DELETE.
/// </summary>
public sealed class McpNoDeleteHttpHandler : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.Method == HttpMethod.Delete)
            throw new InvalidOperationException(AppConstants.McpDeleteRefusedMessage);
        return base.SendAsync(request, cancellationToken);
    }
}
