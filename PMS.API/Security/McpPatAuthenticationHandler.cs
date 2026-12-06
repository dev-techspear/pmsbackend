using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PMS.Application.Services.Interfaces;
using PMS.Domain.Constants;
using PMS.Infrastructure.Data;

namespace PMS.API.Security;

/// <summary>
/// Authenticates Authorization: Bearer pms_pat_... personal access tokens for the MCP and API.
/// </summary>
public sealed class McpPatAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string SchemeName = "McpPat";
    public const string TokenIdClaim = AppConstants.McpTokenIdClaim;
    public const string ScopeClaim = AppConstants.McpScopeClaim;

    public McpPatAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : base(options, logger, encoder)
    {
    }

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (string.IsNullOrWhiteSpace(header) || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return AuthenticateResult.NoResult();

        var plaintext = header["Bearer ".Length..].Trim();
        if (!plaintext.StartsWith(AppConstants.McpTokenPrefix, StringComparison.Ordinal))
            return AuthenticateResult.NoResult();

        var tokens = Context.RequestServices.GetRequiredService<IPersonalAccessTokenService>();
        var pat = await tokens.FindActiveByPlaintextAsync(plaintext, Context.RequestAborted);
        if (pat is null)
            return AuthenticateResult.Fail("The personal access token is invalid, expired or revoked.");

        var db = Context.RequestServices.GetRequiredService<ApplicationDbContext>();
        var user = await db.Users.Include(u => u.Role)
            .FirstOrDefaultAsync(u => u.Id == pat.UserId && u.IsActive && !u.IsDeleted, Context.RequestAborted);
        if (user is null)
            return AuthenticateResult.Fail("The personal access token user is not active.");

        pat.LastUsedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(Context.RequestAborted);

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Email, user.Email ?? string.Empty),
            new(ClaimTypes.Name, user.Username ?? string.Empty),
            new(ClaimTypes.Role, user.Role?.Name ?? AppConstants.RoleEmployee),
            new(TokenIdClaim, pat.Id.ToString()),
        };
        foreach (var scope in (pat.Scopes ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            claims.Add(new Claim(ScopeClaim, scope));

        if (user.IsExternal)
            claims.Add(new Claim("utype", "EXTERNAL"));

        var identity = new ClaimsIdentity(claims, SchemeName);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, SchemeName);
        return AuthenticateResult.Success(ticket);
    }
}
