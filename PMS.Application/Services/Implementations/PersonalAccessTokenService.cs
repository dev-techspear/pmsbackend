using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PMS.Application.Common;
using PMS.Application.Common.Interfaces;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;
using PMS.Domain.Entities;

namespace PMS.Application.Services.Implementations;

public class PersonalAccessTokenService : BaseService<PersonalAccessTokenService>, IPersonalAccessTokenService
{
    private readonly IApplicationDbContext _context;

    public PersonalAccessTokenService(ILogger<PersonalAccessTokenService> logger, IApplicationDbContext context) : base(logger)
    {
        _context = context;
    }

    public async Task<PersonalAccessTokenCreatedDto> CreateAsync(int userId, string name, IReadOnlyList<string> scopes, int? expiresInDays = null, CancellationToken cancellationToken = default)
    {
        return await ExecuteAsync(async () =>
        {
            if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > AppConstants.McpTokenNameMaxLength)
                throw new InvalidOperationException(AppConstants.McpTokenNameInvalidMessage);

            var normalized = NormalizeScopes(scopes);

            // Non-admin write tokens are short-lived; Admin keeps the full lifetime options.
            var roleName = await _context.Users.Where(u => u.Id == userId)
                .Select(u => u.Role != null ? u.Role.Name : null).FirstOrDefaultAsync(cancellationToken);
            var isAdmin = string.Equals(roleName, AppConstants.RoleAdmin, StringComparison.OrdinalIgnoreCase);
            var restrictedWrite = !isAdmin && normalized.Contains(AppConstants.McpScopeWrite);

            var lifetimeDays = expiresInDays
                ?? (restrictedWrite ? AppConstants.McpNonAdminWriteMaxLifetimeDays : AppConstants.McpTokenLifetimeDays);
            if (!AppConstants.McpTokenLifetimeOptionsDays.Contains(lifetimeDays))
                throw new InvalidOperationException(AppConstants.McpTokenLifetimeInvalidMessage);
            if (restrictedWrite && lifetimeDays > AppConstants.McpNonAdminWriteMaxLifetimeDays)
                throw new InvalidOperationException(AppConstants.McpNonAdminWriteLifetimeMessage);

            var activeCount = await _context.PersonalAccessTokens
                .CountAsync(t => t.UserId == userId && t.RevokedAt == null && t.ExpiresAt > DateTime.UtcNow, cancellationToken);
            if (activeCount >= AppConstants.McpTokensPerUserLimit)
                throw new InvalidOperationException(AppConstants.McpTokenLimitMessage);

            var plaintext = AppConstants.McpTokenPrefix + Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
            var prefix = plaintext[..Math.Min(AppConstants.McpTokenVisiblePrefixLength, plaintext.Length)];
            var now = DateTime.UtcNow;
            var entity = new PersonalAccessToken
            {
                UserId = userId,
                TokenHash = Hash(plaintext),
                Prefix = prefix,
                Name = name.Trim(),
                Scopes = string.Join(",", normalized),
                CreatedAt = now,
                ExpiresAt = now.AddDays(lifetimeDays),
            };
            _context.PersonalAccessTokens.Add(entity);
            await _context.SaveChangesAsync(cancellationToken);

            return new PersonalAccessTokenCreatedDto(
                entity.Id, entity.Name, entity.Prefix, normalized, entity.CreatedAt, entity.ExpiresAt, plaintext);
        }, "CreatePersonalAccessToken");
    }

    public async Task<IReadOnlyList<PersonalAccessTokenListItemDto>> ListAsync(int userId, CancellationToken cancellationToken = default)
    {
        return await ExecuteAsync(async () =>
        {
            var rows = await _context.PersonalAccessTokens
                .Where(t => t.UserId == userId)
                .OrderByDescending(t => t.CreatedAt)
                .Select(t => new { t.Id, t.Name, t.Prefix, t.Scopes, t.CreatedAt, t.ExpiresAt, t.LastUsedAt, t.RevokedAt })
                .ToListAsync(cancellationToken);

            return (IReadOnlyList<PersonalAccessTokenListItemDto>)rows.Select(t => new PersonalAccessTokenListItemDto(
                t.Id, t.Name, t.Prefix, SplitScopes(t.Scopes), t.CreatedAt, t.ExpiresAt, t.LastUsedAt, t.RevokedAt)).ToList();
        }, "ListPersonalAccessTokens");
    }

    public async Task<bool> RevokeAsync(int userId, int tokenId, CancellationToken cancellationToken = default)
    {
        return await ExecuteAsync(async () =>
        {
            var token = await _context.PersonalAccessTokens
                .FirstOrDefaultAsync(t => t.Id == tokenId && t.UserId == userId, cancellationToken);
            if (token is null) return false;
            if (token.RevokedAt is null)
            {
                token.RevokedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync(cancellationToken);
            }
            return true;
        }, "RevokePersonalAccessToken");
    }

    public async Task<PersonalAccessToken?> FindActiveByPlaintextAsync(string plaintext, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(plaintext) || !plaintext.StartsWith(AppConstants.McpTokenPrefix, StringComparison.Ordinal))
            return null;

        var hash = Hash(plaintext);
        var prefix = plaintext[..Math.Min(AppConstants.McpTokenVisiblePrefixLength, plaintext.Length)];
        var now = DateTime.UtcNow;
        var candidates = await _context.PersonalAccessTokens
            .Where(t => t.Prefix == prefix && t.RevokedAt == null && t.ExpiresAt > now)
            .ToListAsync(cancellationToken);

        foreach (var candidate in candidates)
        {
            if (FixedTimeEqualsHex(candidate.TokenHash, hash))
                return candidate;
        }
        return null;
    }

    private static IReadOnlyList<string> NormalizeScopes(IReadOnlyList<string> scopes)
    {
        if (scopes is null || scopes.Count == 0)
            throw new InvalidOperationException(AppConstants.McpTokenScopesInvalidMessage);

        var allowed = new HashSet<string>(StringComparer.Ordinal)
        {
            AppConstants.McpScopeRead,
            AppConstants.McpScopeWrite,
        };
        var normalized = scopes
            .Select(s => (s ?? string.Empty).Trim().ToLowerInvariant())
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToList();

        if (normalized.Count == 0 || normalized.Any(s => !allowed.Contains(s)))
            throw new InvalidOperationException(AppConstants.McpTokenScopesInvalidMessage);

        return normalized;
    }

    private static IReadOnlyList<string> SplitScopes(string scopes) =>
        (scopes ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    internal static string Hash(string raw) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw))).ToLowerInvariant();

    private static bool FixedTimeEqualsHex(string stored, string computed)
    {
        var a = Encoding.UTF8.GetBytes(stored);
        var b = Encoding.UTF8.GetBytes(computed);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }
}
