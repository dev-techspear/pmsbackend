using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PMS.Application.Common;
using PMS.Application.Common.Interfaces;
using PMS.Application.DTOs.Assistant;
using PMS.Application.DTOs.Responses;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;
using PMS.Domain.Entities;
using Task = System.Threading.Tasks.Task;

namespace PMS.Application.Services.Implementations;

public sealed class AssistantHistoryService : IAssistantHistoryService
{
    private readonly IApplicationDbContext _db;
    private readonly AssistantOptions _options;

    public AssistantHistoryService(IApplicationDbContext db, IOptions<AssistantOptions> options)
    {
        _db = db;
        _options = options.Value;
    }

    public async Task<AssistantSessionResponse> GetSessionAsync(int userId, CancellationToken cancellationToken = default)
    {
        var session = await ActiveSessionAsync(userId, cancellationToken);
        return await ToResponseAsync(session, cancellationToken);
    }

    public async Task<AssistantSessionResponse> ClearSessionAsync(int userId, CancellationToken cancellationToken = default)
    {
        var sessions = await SessionsFor(userId).ToListAsync(cancellationToken);
        var ids = sessions.Select(s => s.Id).ToList();
        if (ids.Count > 0)
        {
            var messages = await _db.AssistantMessages.Where(m => ids.Contains(m.SessionId)).ToListAsync(cancellationToken);
            var operations = await _db.AssistantPendingOperations.Where(o => ids.Contains(o.SessionId)).ToListAsync(cancellationToken);
            _db.AssistantMessages.RemoveRange(messages);
            _db.AssistantPendingOperations.RemoveRange(operations);
            _db.AssistantSessions.RemoveRange(sessions);
            await _db.SaveChangesAsync(cancellationToken);
        }

        var session = await ActiveSessionAsync(userId, cancellationToken);
        return await ToResponseAsync(session, cancellationToken);
    }

    public async Task AppendAsync(int userId, string role, string content, string? responseType, string? dataJson, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(role) || role.Length > AppConstants.AssistantRoleMaxLength)
            throw new ArgumentException("The message role is not valid.", nameof(role));
        if (content == null)
            throw new ArgumentNullException(nameof(content));

        var session = await ActiveSessionAsync(userId, cancellationToken);
        var now = DateTime.UtcNow;
        _db.AssistantMessages.Add(new AssistantMessage
        {
            SessionId = session.Id,
            Role = role,
            Content = AssistantSecretRedactor.Redact(content, _options.Nvidia.ApiKey),
            ResponseType = responseType,
            DataJson = dataJson == null ? null : AssistantSecretRedactor.Redact(dataJson, _options.Nvidia.ApiKey),
            CreatedAt = now,
        });
        session.LastActivityAt = now;
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<LlmMessage>> LoadRecentTurnsAsync(int userId, CancellationToken cancellationToken = default)
    {
        var session = await FindActiveAsync(userId, cancellationToken);
        if (session == null) return [];
        var messages = await RecentAsync(session.Id, AppConstants.AssistantHistoryTurns, cancellationToken);
        return messages.Select(m => new LlmMessage { Role = m.Role, Content = m.Content }).ToList();
    }

    public async Task<int> CountUserMessagesSinceAsync(int userId, DateTime utcFrom, CancellationToken cancellationToken = default)
    {
        var sessionIds = await SessionsFor(userId).Select(s => s.Id).ToListAsync(cancellationToken);
        if (sessionIds.Count == 0) return 0;
        return await _db.AssistantMessages.CountAsync(
            m => sessionIds.Contains(m.SessionId)
                 && m.Role == AppConstants.AssistantRoleUser
                 && m.CreatedAt >= utcFrom,
            cancellationToken);
    }

    private async Task<AssistantSession> ActiveSessionAsync(int userId, CancellationToken cancellationToken)
    {
        var existing = await FindActiveAsync(userId, cancellationToken);
        if (existing != null) return existing;

        var now = DateTime.UtcNow;
        var session = new AssistantSession
        {
            UserId = userId,
            CreatedAt = now,
            LastActivityAt = now,
        };
        _db.AssistantSessions.Add(session);
        await _db.SaveChangesAsync(cancellationToken);
        return session;
    }

    private async Task<AssistantSession?> FindActiveAsync(int userId, CancellationToken cancellationToken)
    {
        var session = await SessionsFor(userId)
            .OrderByDescending(s => s.LastActivityAt)
            .ThenByDescending(s => s.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (session == null) return null;
        var idle = TimeSpan.FromMinutes(AppConstants.AssistantSessionIdleMinutes);
        return DateTime.UtcNow - session.LastActivityAt >= idle ? null : session;
    }

    private IQueryable<AssistantSession> SessionsFor(int userId) =>
        _db.AssistantSessions.Where(s => s.UserId == userId);

    private async Task<AssistantSessionResponse> ToResponseAsync(AssistantSession session, CancellationToken cancellationToken)
    {
        var messages = await RecentAsync(session.Id, AppConstants.AssistantSessionMessageCap, cancellationToken);
        return new AssistantSessionResponse
        {
            SessionId = session.Id,
            Messages = messages.Select(m => new AssistantMessageResponse
            {
                Role = m.Role,
                Content = m.Content,
                ResponseType = m.ResponseType,
                Data = string.IsNullOrWhiteSpace(m.DataJson) ? null : JsonNode.Parse(m.DataJson),
            }).ToList(),
        };
    }

    private async Task<List<AssistantMessage>> RecentAsync(int sessionId, int cap, CancellationToken cancellationToken)
    {
        var newest = await _db.AssistantMessages
            .Where(m => m.SessionId == sessionId)
            .OrderByDescending(m => m.CreatedAt)
            .ThenByDescending(m => m.Id)
            .Take(cap)
            .ToListAsync(cancellationToken);
        newest.Reverse();
        return newest;
    }
}
