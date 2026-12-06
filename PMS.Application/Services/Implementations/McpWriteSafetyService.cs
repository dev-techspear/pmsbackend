using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PMS.Application.Common;
using PMS.Application.Common.Interfaces;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;
using PMS.Domain.Entities;

namespace PMS.Application.Services.Implementations;

public class McpWriteSafetyService : BaseService<McpWriteSafetyService>, IMcpWriteSafetyService
{
    private readonly IApplicationDbContext _context;

    public McpWriteSafetyService(ILogger<McpWriteSafetyService> logger, IApplicationDbContext context) : base(logger)
    {
        _context = context;
    }

    public async Task<McpWriteGateResult> BeginAsync(
        int tokenId,
        int itemCount,
        bool dryRun,
        string? idempotencyKey,
        string dryRunPreview,
        CancellationToken cancellationToken = default)
    {
        return await ExecuteAsync(async () =>
        {
            if (itemCount < 1 || itemCount > AppConstants.McpMaxItemsPerCall)
                return new McpWriteGateResult(McpWriteGateKind.Refused, AppConstants.McpMaxItemsRefusedMessage);

            var key = NormalizeKey(idempotencyKey);
            if (key != null)
            {
                var existing = await _context.McpIdempotencyKeys
                    .AsNoTracking()
                    .FirstOrDefaultAsync(k => k.TokenId == tokenId && k.Key == key, cancellationToken);
                if (existing != null)
                    return new McpWriteGateResult(McpWriteGateKind.Replay, existing.ResultPayload);
            }

            if (dryRun)
                return new McpWriteGateResult(McpWriteGateKind.DryRun, dryRunPreview);

            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var usage = await _context.McpUsageDaily
                .FirstOrDefaultAsync(u => u.TokenId == tokenId && u.UsageDate == today, cancellationToken);
            var used = usage?.WriteCount ?? 0;
            if (used + itemCount > AppConstants.McpDailyWriteCap)
                return new McpWriteGateResult(McpWriteGateKind.Refused, AppConstants.McpDailyWriteCapMessage);

            return new McpWriteGateResult(McpWriteGateKind.Proceed, string.Empty);
        }, "McpWriteSafetyBegin");
    }

    public async System.Threading.Tasks.Task CompleteAsync(
        int tokenId,
        int itemCount,
        string? idempotencyKey,
        string resultPayload,
        CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            if (itemCount < 1)
                throw new InvalidOperationException(AppConstants.McpMaxItemsRefusedMessage);

            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var usage = await _context.McpUsageDaily
                .FirstOrDefaultAsync(u => u.TokenId == tokenId && u.UsageDate == today, cancellationToken);
            if (usage == null)
            {
                usage = new McpUsageDaily
                {
                    TokenId = tokenId,
                    UsageDate = today,
                    WriteCount = 0,
                };
                _context.McpUsageDaily.Add(usage);
            }

            if (usage.WriteCount + itemCount > AppConstants.McpDailyWriteCap)
                throw new InvalidOperationException(AppConstants.McpDailyWriteCapMessage);

            usage.WriteCount += itemCount;

            var key = NormalizeKey(idempotencyKey);
            if (key != null)
            {
                var exists = await _context.McpIdempotencyKeys
                    .AnyAsync(k => k.TokenId == tokenId && k.Key == key, cancellationToken);
                if (!exists)
                {
                    _context.McpIdempotencyKeys.Add(new McpIdempotencyKey
                    {
                        TokenId = tokenId,
                        Key = key,
                        ResultPayload = resultPayload,
                        CreatedAt = DateTime.UtcNow,
                    });
                }
            }

            await _context.SaveChangesAsync(cancellationToken);
            return true;
        }, "McpWriteSafetyComplete");
    }

    private static string? NormalizeKey(string? idempotencyKey)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
            return null;
        var key = idempotencyKey.Trim();
        if (key.Length > AppConstants.McpIdempotencyKeyMaxLength)
            throw new InvalidOperationException(AppConstants.McpIdempotencyKeyInvalidMessage);
        return key;
    }
}
