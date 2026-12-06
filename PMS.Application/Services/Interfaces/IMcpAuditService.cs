using PMS.Domain.Entities;

namespace PMS.Application.Services.Interfaces;

public interface IMcpAuditService
{
    System.Threading.Tasks.Task RecordAsync(
        int tokenId,
        int userId,
        string toolName,
        string? argumentsRedacted,
        string outcome,
        int durationMs,
        CancellationToken cancellationToken = default);

    System.Threading.Tasks.Task<IReadOnlyList<McpAuditLog>> ListAsync(
        int? tokenId,
        int skip,
        int take,
        CancellationToken cancellationToken = default);

    string RedactArguments(string? rawJson);
}
