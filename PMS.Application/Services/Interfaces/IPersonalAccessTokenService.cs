using PMS.Domain.Entities;

namespace PMS.Application.Services.Interfaces;

public interface IPersonalAccessTokenService
{
    Task<PersonalAccessTokenCreatedDto> CreateAsync(int userId, string name, IReadOnlyList<string> scopes, int? expiresInDays = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PersonalAccessTokenListItemDto>> ListAsync(int userId, CancellationToken cancellationToken = default);
    Task<bool> RevokeAsync(int userId, int tokenId, CancellationToken cancellationToken = default);
    Task<PersonalAccessToken?> FindActiveByPlaintextAsync(string plaintext, CancellationToken cancellationToken = default);
}

public sealed record PersonalAccessTokenCreatedDto(
    int Id,
    string Name,
    string Prefix,
    IReadOnlyList<string> Scopes,
    DateTime CreatedAt,
    DateTime ExpiresAt,
    string Token);

public sealed record PersonalAccessTokenListItemDto(
    int Id,
    string Name,
    string Prefix,
    IReadOnlyList<string> Scopes,
    DateTime CreatedAt,
    DateTime ExpiresAt,
    DateTime? LastUsedAt,
    DateTime? RevokedAt);
