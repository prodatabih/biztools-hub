using System.Security.Claims;
using System.Text.Encodings.Web;
using BizTools.Api.Security;
using BizTools.Core.Application.Abstractions;
using BizTools.Core.Application.Services;
using BizTools.Core.Domain.Entities;
using BizTools.Core.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace BizTools.Api.Mcp;

/// <summary>
/// Šema prijave za /mcp isključivo putem Authorization: Bearer bt_mcp_...
/// Cookie sesija je strogo zabranjena na /mcp; prava se računaju istom fabrikom claimova na svakom pozivu.
/// </summary>
public sealed class McpTokenAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    CoreDbContext db,
    IRlsBypassAccessor rlsBypass,
    UserManager<AppUser> userManager,
    IUserClaimsPrincipalFactory<AppUser> claimsFactory)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "McpToken";
    private const string GenericFailureMessage = "Neispravan ili istekao MCP token.";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue("Authorization", out var headerValues))
            return AuthenticateResult.Fail(GenericFailureMessage);

        var authHeader = headerValues.ToString();
        if (!authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return AuthenticateResult.Fail(GenericFailureMessage);

        var plaintext = authHeader["Bearer ".Length..].Trim();
        var validPrefix = !string.IsNullOrEmpty(plaintext) &&
            (plaintext.StartsWith(McpTokenService.TokenPrefixMarker, StringComparison.Ordinal) ||
             plaintext.StartsWith(McpTokenService.OAuthTokenPrefixMarker, StringComparison.Ordinal));
        if (!validPrefix)
            return AuthenticateResult.Fail(GenericFailureMessage);

        var hash = McpTokenService.ComputeSha256Hex(plaintext);
        var now = DateTimeOffset.UtcNow;

        McpToken? token;
        using (rlsBypass.BeginBypass())
        {
            token = await db.McpTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, Context.RequestAborted);
        }

        if (token is null || !token.IsActive(now))
            return AuthenticateResult.Fail(GenericFailureMessage);

        var user = await userManager.FindByIdAsync(token.UserId.ToString());
        if (user is null || !user.IsActive || !user.IsLinkedToProfile || user.MustChangePassword)
            return AuthenticateResult.Fail(GenericFailureMessage);

        if (await userManager.IsLockedOutAsync(user))
            return AuthenticateResult.Fail(GenericFailureMessage);

        var principal = await claimsFactory.CreateAsync(user);
        if (principal.Identity is ClaimsIdentity identity)
        {
            identity.AddClaim(new Claim(HttpCurrentUser.McpTokenIdClaimType, token.Id.ToString()));
            identity.AddClaim(new Claim(HttpCurrentUser.McpTokenNameClaimType, token.Name));
        }

        try
        {
            using (rlsBypass.BeginBypass())
            {
                token.LastUsedAt = now;
                await db.SaveChangesAsync(Context.RequestAborted);
            }
        }
        catch
        {
            // Ažuriranje LastUsedAt ne smije oboriti MCP zahtjev
        }

        return AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        var baseUrl = $"{Request.Scheme}://{Request.Host}";
        Response.Headers["WWW-Authenticate"] =
            $"Bearer resource_metadata=\"{baseUrl}/.well-known/oauth-protected-resource/mcp\", scope=\"mcp:access\"";
        return Task.CompletedTask;
    }
}
