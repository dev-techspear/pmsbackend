namespace PMS.Application.Services.Interfaces;

public interface IMcpWriteSafetyService
{
    /// <summary>
    /// Gates a write: refuses over-cap / over-items, returns dry-run preview, replays idempotent results, or allows proceed.
    /// </summary>
    Task<McpWriteGateResult> BeginAsync(
        int tokenId,
        int itemCount,
        bool dryRun,
        string? idempotencyKey,
        string dryRunPreview,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Records a completed write against the daily cap and stores the idempotency result when a key was provided.
    /// </summary>
    System.Threading.Tasks.Task CompleteAsync(
        int tokenId,
        int itemCount,
        string? idempotencyKey,
        string resultPayload,
        CancellationToken cancellationToken = default);
}

public sealed record McpWriteGateResult(McpWriteGateKind Kind, string Message);

public enum McpWriteGateKind
{
    Proceed,
    DryRun,
    Replay,
    Refused,
}
