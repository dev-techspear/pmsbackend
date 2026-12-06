using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PMS.Application.Common;
using PMS.Application.Common.Interfaces;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;
using PMS.Domain.Entities;

namespace PMS.Application.Services.Implementations;

public class McpAuditService : BaseService<McpAuditService>, IMcpAuditService
{
    private readonly IApplicationDbContext _context;

    public McpAuditService(ILogger<McpAuditService> logger, IApplicationDbContext context) : base(logger)
    {
        _context = context;
    }

    public async System.Threading.Tasks.Task RecordAsync(
        int tokenId,
        int userId,
        string toolName,
        string? argumentsRedacted,
        string outcome,
        int durationMs,
        CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var name = toolName.Length > AppConstants.McpAuditToolMaxLength
                ? toolName[..AppConstants.McpAuditToolMaxLength]
                : toolName;
            var outc = outcome.Length > AppConstants.McpAuditOutcomeMaxLength
                ? outcome[..AppConstants.McpAuditOutcomeMaxLength]
                : outcome;
            _context.McpAuditLogs.Add(new McpAuditLog
            {
                TokenId = tokenId,
                UserId = userId,
                ToolName = name,
                ArgumentsRedacted = argumentsRedacted,
                Outcome = outc,
                DurationMs = durationMs,
                CreatedAt = DateTime.UtcNow,
            });
            await _context.SaveChangesAsync(cancellationToken);

            var cutoff = DateTime.UtcNow.AddDays(-AppConstants.McpAuditRetentionDays);
            var stale = await _context.McpAuditLogs.Where(a => a.CreatedAt < cutoff).Take(100).ToListAsync(cancellationToken);
            if (stale.Count > 0)
            {
                _context.McpAuditLogs.RemoveRange(stale);
                await _context.SaveChangesAsync(cancellationToken);
            }
            return true;
        }, "McpAuditRecord");
    }

    public async System.Threading.Tasks.Task<IReadOnlyList<McpAuditLog>> ListAsync(
        int? tokenId,
        int skip,
        int take,
        CancellationToken cancellationToken = default)
    {
        return await ExecuteAsync(async () =>
        {
            var q = _context.McpAuditLogs.AsNoTracking().AsQueryable();
            if (tokenId != null) q = q.Where(a => a.TokenId == tokenId);
            return (IReadOnlyList<McpAuditLog>)await q
                .OrderByDescending(a => a.CreatedAt)
                .Skip(Math.Max(0, skip))
                .Take(Math.Clamp(take, 1, AppConstants.McpMaxPageSize))
                .ToListAsync(cancellationToken);
        }, "McpAuditList");
    }

    public string RedactArguments(string? rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson)) return "{}";
        try
        {
            var node = JsonNode.Parse(rawJson);
            if (node is null) return AppConstants.McpRedactedPlaceholder;
            RedactNode(node);
            return node.ToJsonString();
        }
        catch (JsonException)
        {
            return AppConstants.McpRedactedPlaceholder;
        }
    }

    private static void RedactNode(JsonNode node)
    {
        if (node is JsonObject obj)
        {
            foreach (var prop in obj.ToList())
            {
                if (IsSecretKey(prop.Key))
                {
                    obj[prop.Key] = AppConstants.McpRedactedPlaceholder;
                    continue;
                }
                if (prop.Value != null) RedactNode(prop.Value);
            }
        }
        else if (node is JsonArray arr)
        {
            foreach (var child in arr)
            {
                if (child != null) RedactNode(child);
            }
        }
    }

    private static bool IsSecretKey(string key) =>
        AppConstants.McpAuditSecretKeyTokens.Any(t => key.Contains(t, StringComparison.OrdinalIgnoreCase));
}
