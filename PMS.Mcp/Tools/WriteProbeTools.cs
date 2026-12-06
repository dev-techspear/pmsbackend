using System.ComponentModel;
using ModelContextProtocol.Server;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;

namespace PMS.Mcp.Tools;

[McpServerToolType]
public sealed class WriteProbeTools
{
    private readonly McpRequestContext _ctx;
    private readonly IMcpWriteSafetyService _safety;

    public WriteProbeTools(McpRequestContext ctx, IMcpWriteSafetyService safety)
    {
        _ctx = ctx;
        _safety = safety;
    }

    [McpServerTool(
            Name = AppConstants.McpToolWriteProbe,
            ReadOnly = false,
            Destructive = false,
            Idempotent = true),
        Description(AppConstants.McpToolWriteProbeDescription)]
    public async Task<string> WriteProbe(
        [Description("How many write units this call consumes")] int items = 1,
        [Description("When true, preview only — no write is recorded")] bool dryRun = false,
        [Description("Client idempotency key so retries write once")] string? idempotencyKey = null,
        CancellationToken cancellationToken = default)
    {
        await _ctx.EnsureScopeAsync(cancellationToken);
        var tokenId = _ctx.TokenId;
        var count = items < 1 ? 1 : items;
        var preview = AppConstants.McpDryRunPrefix + "would_write=" + count;

        var gate = await _safety.BeginAsync(tokenId, count, dryRun, idempotencyKey, preview, cancellationToken);
        if (gate.Kind != McpWriteGateKind.Proceed)
            return gate.Message;

        var payload = "wrote=" + count;
        await _safety.CompleteAsync(tokenId, count, idempotencyKey, payload, cancellationToken);
        return payload;
    }
}
