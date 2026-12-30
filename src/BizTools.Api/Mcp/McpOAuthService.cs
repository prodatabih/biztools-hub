using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BizTools.Core.Application.Abstractions;
using BizTools.Core.Application.Services;
using BizTools.Core.Contracts.Platform;
using BizTools.Core.Domain.Entities;
using BizTools.Core.Domain.Security;
using BizTools.Core.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BizTools.Api.Mcp;

/// <summary>
/// OAuth 2.1 + PKCE (S256) server za /mcp kompatibilan sa MCP Authorization Spec (2025-11-25):
/// - RFC 9728 Protected Resource Metadata (/.well-known/oauth-protected-resource)
/// - RFC 8414 Authorization Server Metadata (/.well-known/oauth-authorization-server)
/// - RFC 7591 Dynamic Client Registration (/oauth/register)
/// - Client ID Metadata Documents (CIMD, npr. Google Gemini Web accountlinking.google.com)
/// - Authorization Code + PKCE S256 + Refresh Token Rotation + RFC 7009 Revocation.
/// </summary>
public sealed class McpOAuthService(
    CoreDbContext db,
    IRlsBypassAccessor rlsBypass,
    UserManager<AppUser> userManager,
    IUserClaimsPrincipalFactory<AppUser> claimsFactory,
    IHttpClientFactory httpClientFactory,
    ILogger<McpOAuthService> logger)
{
    private static readonly TimeSpan AuthCodeLifetime = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan AccessTokenLifetime = TimeSpan.FromHours(1);
    private static readonly TimeSpan RefreshSlidingLifetime = TimeSpan.FromDays(30);
    private static readonly TimeSpan RefreshAbsoluteLifetime = TimeSpan.FromDays(90);

    public async Task<OAuthRegisterResponse> RegisterClientAsync(OAuthRegisterRequest request, CancellationToken ct)
    {
        var uris = (request.RedirectUris ?? [])
            .Select(u => u?.Trim() ?? string.Empty)
            .Where(u => !string.IsNullOrEmpty(u))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (uris.Count == 0)
            throw new OAuthProtocolException("invalid_redirect_uri", "Najmanje jedan redirect_uri je obavezan.");

        foreach (var uri in uris)
        {
            if (!IsValidRedirectUri(uri))
                throw new OAuthProtocolException("invalid_redirect_uri", $"Neispravan redirect_uri: {uri}");
        }

        var clientName = string.IsNullOrWhiteSpace(request.ClientName) ? "AI klijent" : request.ClientName.Trim();
        if (clientName.Length > 200) clientName = clientName[..200];

        var clientId = "bt_cli_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var authMethod = string.IsNullOrWhiteSpace(request.TokenEndpointAuthMethod)
            ? "none"
            : request.TokenEndpointAuthMethod.Trim();

        string? clientSecret = null;
        string? clientSecretHash = null;
        if (string.Equals(authMethod, "client_secret_post", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(authMethod, "client_secret_basic", StringComparison.OrdinalIgnoreCase))
        {
            clientSecret = "bt_sec_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
            clientSecretHash = McpTokenService.ComputeSha256Hex(clientSecret);
        }
        else
        {
            authMethod = "none";
        }

        var entity = new McpOAuthClient
        {
            ClientId = clientId,
            ClientName = clientName,
            ClientSecretHash = clientSecretHash,
            RedirectUrisJson = JsonSerializer.Serialize(uris),
            IsMetadataDocument = false,
            CreatedAt = DateTimeOffset.UtcNow
        };

        using (rlsBypass.BeginBypass())
        {
            db.McpOAuthClients.Add(entity);
            await db.SaveChangesAsync(ct);
        }

        return new OAuthRegisterResponse(
            ClientId: clientId,
            ClientSecret: clientSecret,
            ClientName: clientName,
            RedirectUris: uris,
            GrantTypes: ["authorization_code", "refresh_token"],
            ResponseTypes: ["code"],
            TokenEndpointAuthMethod: authMethod,
            ClientIdIssuedAt: DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    }

    public async Task<McpOAuthClient?> ResolveAndValidateClientAsync(
        string clientId,
        string redirectUri,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(redirectUri))
            return null;

        McpOAuthClient? client;
        using (rlsBypass.BeginBypass())
        {
            client = await db.McpOAuthClients.FirstOrDefaultAsync(c => c.ClientId == clientId, ct);
        }

        if (client is null && clientId.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            client = await TryFetchMetadataDocumentClientAsync(clientId, ct);
        }

        if (client is null)
            return null;

        var registeredUris = JsonSerializer.Deserialize<List<string>>(client.RedirectUrisJson) ?? [];
        if (!MatchesRedirectUri(redirectUri, registeredUris))
        {
            // Za CIMD klijente osvježi dokument ako se redirect_uri promijenio
            if (client.IsMetadataDocument)
            {
                var refreshed = await TryFetchMetadataDocumentClientAsync(clientId, ct, updateExisting: true);
                if (refreshed is not null)
                {
                    registeredUris = JsonSerializer.Deserialize<List<string>>(refreshed.RedirectUrisJson) ?? [];
                    if (MatchesRedirectUri(redirectUri, registeredUris))
                        return refreshed;
                }
            }
            return null;
        }

        return client;
    }

    public async Task<string> CreateAuthorizationCodeAsync(
        AppUser user,
        string clientId,
        string redirectUri,
        string codeChallenge,
        string codeChallengeMethod,
        string? scope,
        string? resource,
        CancellationToken ct)
    {
        if (!string.Equals(codeChallengeMethod, "S256", StringComparison.Ordinal))
            throw new OAuthProtocolException("invalid_request", "Podržana je isključivo PKCE S256 metoda.");

        if (string.IsNullOrWhiteSpace(codeChallenge) || codeChallenge.Length is < 32 or > 256)
            throw new OAuthProtocolException("invalid_request", "Neispravan code_challenge.");

        // Provjeri da korisnik ima pravo mcp.use
        var principal = await claimsFactory.CreateAsync(user);
        var hasMcp = principal.Claims.Any(c =>
            c.Type == CorePermissions.ClaimType &&
            string.Equals(c.Value, CorePermissions.McpUse, StringComparison.Ordinal));
        if (!hasMcp)
            throw new OAuthProtocolException("access_denied", "Vaš nalog nema dozvolu za MCP pristup iz chata.");

        var plaintextCode = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var now = DateTimeOffset.UtcNow;

        using (rlsBypass.BeginBypass())
        {
            db.McpOAuthAuthorizationCodes.Add(new McpOAuthAuthorizationCode
            {
                CodeHash = McpTokenService.ComputeSha256Hex(plaintextCode),
                ClientId = clientId,
                UserId = user.Id,
                RedirectUri = redirectUri,
                CodeChallenge = codeChallenge,
                CodeChallengeMethod = "S256",
                Scope = string.IsNullOrWhiteSpace(scope) ? "mcp:access" : scope.Trim(),
                Resource = string.IsNullOrWhiteSpace(resource) ? null : resource.Trim(),
                CreatedAt = now,
                ExpiresAt = now.Add(AuthCodeLifetime)
            });

            var client = await db.McpOAuthClients.FirstOrDefaultAsync(c => c.ClientId == clientId, ct);
            if (client is not null)
                client.LastUsedAt = now;

            await db.SaveChangesAsync(ct);
        }

        return plaintextCode;
    }

    public async Task<OAuthTokenResponse> ExchangeAuthorizationCodeAsync(
        string code,
        string codeVerifier,
        string redirectUri,
        string? clientId,
        string? clientSecret,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(codeVerifier))
            throw new OAuthProtocolException("invalid_request", "Nedostaje code ili code_verifier.");

        var codeHash = McpTokenService.ComputeSha256Hex(code.Trim());
        var now = DateTimeOffset.UtcNow;

        using (rlsBypass.BeginBypass())
        {
            var record = await db.McpOAuthAuthorizationCodes
                .FirstOrDefaultAsync(c => c.CodeHash == codeHash, ct);

            if (record is null || record.ConsumedAt is not null || record.ExpiresAt <= now)
                throw new OAuthProtocolException("invalid_grant", "Autorizacijski kod je neispravan ili je istekao.");

            // Odmah označi kao iskorišten (single-use)
            record.ConsumedAt = now;
            await db.SaveChangesAsync(ct);

            if (!string.IsNullOrWhiteSpace(clientId) &&
                !string.Equals(record.ClientId, clientId.Trim(), StringComparison.Ordinal))
                throw new OAuthProtocolException("invalid_grant", "Client ID se ne poklapa.");

            if (!string.IsNullOrWhiteSpace(redirectUri) &&
                !string.Equals(record.RedirectUri, redirectUri.Trim(), StringComparison.Ordinal))
                throw new OAuthProtocolException("invalid_grant", "redirect_uri se ne poklapa.");

            if (!VerifyPkceS256(codeVerifier.Trim(), record.CodeChallenge))
                throw new OAuthProtocolException("invalid_grant", "PKCE verifikacija nije uspjela.");

            var client = await db.McpOAuthClients.FirstOrDefaultAsync(c => c.ClientId == record.ClientId, ct);
            if (client?.ClientSecretHash is not null)
            {
                var providedHash = string.IsNullOrEmpty(clientSecret) ? "" : McpTokenService.ComputeSha256Hex(clientSecret);
                if (!CryptographicOperations.FixedTimeEquals(
                        Encoding.UTF8.GetBytes(providedHash),
                        Encoding.UTF8.GetBytes(client.ClientSecretHash)))
                    throw new OAuthProtocolException("invalid_client", "Neispravna tajna klijenta.");
            }

            var user = await userManager.FindByIdAsync(record.UserId.ToString());
            if (user is null || !user.IsActive || !user.IsLinkedToProfile || user.MustChangePassword)
                throw new OAuthProtocolException("invalid_grant", "Korisnički nalog nije aktivan.");

            var clientName = client?.ClientName ?? "AI klijent";
            return await IssueTokenPairInternalAsync(user, record.ClientId, clientName, record.Scope, record.Resource, now, ct);
        }
    }

    public async Task<OAuthTokenResponse> RefreshAccessTokenAsync(
        string refreshToken,
        string? clientId,
        string? clientSecret,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
            throw new OAuthProtocolException("invalid_request", "Nedostaje refresh_token.");

        var hash = McpTokenService.ComputeSha256Hex(refreshToken.Trim());
        var now = DateTimeOffset.UtcNow;

        using (rlsBypass.BeginBypass())
        {
            var existing = await db.McpOAuthRefreshTokens
                .FirstOrDefaultAsync(t => t.TokenHash == hash, ct);

            if (existing is null || !existing.IsActive(now))
            {
                // Ako je već rotiran refresh token ponovo iskorišten, opozovi sve refresh tokene za tog korisnika i klijenta
                if (existing is not null && existing.ReplacedByTokenId is not null)
                {
                    var family = await db.McpOAuthRefreshTokens
                        .Where(t => t.UserId == existing.UserId && t.ClientId == existing.ClientId && t.RevokedAt == null)
                        .ToListAsync(ct);
                    foreach (var item in family) item.RevokedAt = now;
                    await db.SaveChangesAsync(ct);
                }
                throw new OAuthProtocolException("invalid_grant", "Refresh token je neispravan ili opozvan.");
            }

            if (!string.IsNullOrWhiteSpace(clientId) &&
                !string.Equals(existing.ClientId, clientId.Trim(), StringComparison.Ordinal))
                throw new OAuthProtocolException("invalid_grant", "Client ID se ne poklapa.");

            var client = await db.McpOAuthClients.FirstOrDefaultAsync(c => c.ClientId == existing.ClientId, ct);
            if (client?.ClientSecretHash is not null)
            {
                var providedHash = string.IsNullOrEmpty(clientSecret) ? "" : McpTokenService.ComputeSha256Hex(clientSecret);
                if (!CryptographicOperations.FixedTimeEquals(
                        Encoding.UTF8.GetBytes(providedHash),
                        Encoding.UTF8.GetBytes(client.ClientSecretHash)))
                    throw new OAuthProtocolException("invalid_client", "Neispravna tajna klijenta.");
            }

            var user = await userManager.FindByIdAsync(existing.UserId.ToString());
            if (user is null || !user.IsActive || !user.IsLinkedToProfile || user.MustChangePassword)
                throw new OAuthProtocolException("invalid_grant", "Korisnički nalog nije aktivan.");

            var pair = await IssueTokenPairInternalAsync(
                user, existing.ClientId, existing.ClientName, existing.Scope, existing.Resource, now, ct,
                absoluteExpiresAtOverride: existing.AbsoluteExpiresAt,
                rotatedFrom: existing);

            return pair;
        }
    }

    public async Task RevokeTokenAsync(string token, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token))
            return;

        var hash = McpTokenService.ComputeSha256Hex(token.Trim());
        var now = DateTimeOffset.UtcNow;

        using (rlsBypass.BeginBypass())
        {
            var access = await db.McpTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
            if (access is not null && access.RevokedAt is null)
            {
                access.RevokedAt = now;
                await db.SaveChangesAsync(ct);
                return;
            }

            var refresh = await db.McpOAuthRefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
            if (refresh is not null && refresh.RevokedAt is null)
            {
                refresh.RevokedAt = now;
                await db.SaveChangesAsync(ct);
            }
        }
    }

    private async Task<OAuthTokenResponse> IssueTokenPairInternalAsync(
        AppUser user,
        string clientId,
        string clientName,
        string scope,
        string? resource,
        DateTimeOffset now,
        CancellationToken ct,
        DateTimeOffset? absoluteExpiresAtOverride = null,
        McpOAuthRefreshToken? rotatedFrom = null)
    {
        var accessPlain = McpTokenService.OAuthTokenPrefixMarker +
                          Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        var accessEntity = new McpToken
        {
            UserId = user.Id,
            Name = $"OAuth · {clientName}".Length <= 120 ? $"OAuth · {clientName}" : $"OAuth · {clientName}"[..120],
            TokenPrefix = accessPlain[..16],
            TokenHash = McpTokenService.ComputeSha256Hex(accessPlain),
            CreatedAt = now,
            ExpiresAt = now.Add(AccessTokenLifetime)
        };
        db.McpTokens.Add(accessEntity);

        var refreshPlain = "bt_ref_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        var absExp = absoluteExpiresAtOverride ?? now.Add(RefreshAbsoluteLifetime);
        var slideExp = now.Add(RefreshSlidingLifetime);
        var refreshEntity = new McpOAuthRefreshToken
        {
            TokenHash = McpTokenService.ComputeSha256Hex(refreshPlain),
            ClientId = clientId,
            ClientName = clientName,
            UserId = user.Id,
            Scope = scope,
            Resource = resource,
            CreatedAt = now,
            ExpiresAt = slideExp < absExp ? slideExp : absExp,
            AbsoluteExpiresAt = absExp
        };
        db.McpOAuthRefreshTokens.Add(refreshEntity);

        if (rotatedFrom is not null)
        {
            rotatedFrom.RevokedAt = now;
            rotatedFrom.ReplacedByTokenId = refreshEntity.Id;
        }

        await db.SaveChangesAsync(ct);

        return new OAuthTokenResponse(
            AccessToken: accessPlain,
            TokenType: "Bearer",
            ExpiresIn: (int)AccessTokenLifetime.TotalSeconds,
            RefreshToken: refreshPlain,
            Scope: scope);
    }

    private async Task<McpOAuthClient?> TryFetchMetadataDocumentClientAsync(
        string clientIdUrl,
        CancellationToken ct,
        bool updateExisting = false)
    {
        if (!Uri.TryCreate(clientIdUrl, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return null;

        if (!await IsSafePublicHostAsync(uri.Host, ct))
            return null;

        try
        {
            var http = httpClientFactory.CreateClient("OAuthMetadata");
            http.Timeout = TimeSpan.FromSeconds(5);
            using var resp = await http.GetAsync(uri, ct);
            if (!resp.IsSuccessStatusCode)
                return null;

            var json = await resp.Content.ReadAsStringAsync(ct);
            if (json.Length > 64_000)
                return null;

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var docClientId = root.TryGetProperty("client_id", out var cidProp) ? cidProp.GetString() : null;
            if (!string.Equals(docClientId, clientIdUrl, StringComparison.Ordinal))
                return null;

            var name = root.TryGetProperty("client_name", out var nameProp) && !string.IsNullOrWhiteSpace(nameProp.GetString())
                ? nameProp.GetString()!.Trim()
                : uri.Host;
            if (name.Length > 200) name = name[..200];

            var uris = new List<string>();
            if (root.TryGetProperty("redirect_uris", out var urisProp) && urisProp.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in urisProp.EnumerateArray())
                {
                    var s = item.GetString()?.Trim();
                    if (!string.IsNullOrEmpty(s) && IsValidRedirectUri(s))
                        uris.Add(s);
                }
            }

            if (uris.Count == 0)
                return null;

            using (rlsBypass.BeginBypass())
            {
                var existing = await db.McpOAuthClients.FirstOrDefaultAsync(c => c.ClientId == clientIdUrl, ct);
                if (existing is null)
                {
                    existing = new McpOAuthClient
                    {
                        ClientId = clientIdUrl,
                        ClientName = name,
                        RedirectUrisJson = JsonSerializer.Serialize(uris),
                        IsMetadataDocument = true,
                        CreatedAt = DateTimeOffset.UtcNow
                    };
                    db.McpOAuthClients.Add(existing);
                }
                else if (updateExisting)
                {
                    existing.ClientName = name;
                    existing.RedirectUrisJson = JsonSerializer.Serialize(uris);
                }

                await db.SaveChangesAsync(ct);
                return existing;
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Neuspješno učitavanje CIMD metapodataka za {ClientId}", clientIdUrl);
            return null;
        }
    }

    private static async Task<bool> IsSafePublicHostAsync(string host, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(host) ||
            host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith(".internal", StringComparison.OrdinalIgnoreCase))
            return false;

        try
        {
            var ips = await Dns.GetHostAddressesAsync(host, ct);
            if (ips.Length == 0) return false;
            foreach (var ip in ips)
            {
                if (IPAddress.IsLoopback(ip) || IsPrivateOrLinkLocal(ip))
                    return false;
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsPrivateOrLinkLocal(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        var bytes = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            return bytes[0] == 10
                || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
                || (bytes[0] == 192 && bytes[1] == 168)
                || (bytes[0] == 169 && bytes[1] == 254)
                || bytes[0] == 127
                || bytes[0] == 0;
        }
        return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || (bytes[0] & 0xFE) == 0xFC;
    }

    public static bool IsValidRedirectUri(string uriStr)
    {
        if (!Uri.TryCreate(uriStr, UriKind.Absolute, out var uri))
            return false;

        if (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return true;

        if (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
            (uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
             uri.Host.Equals("127.0.0.1", StringComparison.Ordinal) ||
             uri.Host.Equals("[::1]", StringComparison.Ordinal)))
            return true;

        return false;
    }

    private static bool MatchesRedirectUri(string requested, List<string> registered)
    {
        if (registered.Contains(requested, StringComparer.Ordinal))
            return true;

        // RFC 8252: za loopback redirect URI port može biti dinamičan
        if (!Uri.TryCreate(requested, UriKind.Absolute, out var reqUri))
            return false;

        var isLoopback = reqUri.Scheme == Uri.UriSchemeHttp &&
            (reqUri.Host == "localhost" || reqUri.Host == "127.0.0.1" || reqUri.Host == "[::1]");
        if (!isLoopback)
            return false;

        foreach (var reg in registered)
        {
            if (Uri.TryCreate(reg, UriKind.Absolute, out var regUri) &&
                regUri.Scheme == reqUri.Scheme &&
                string.Equals(regUri.Host, reqUri.Host, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(regUri.AbsolutePath, reqUri.AbsolutePath, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    public static bool VerifyPkceS256(string codeVerifier, string expectedChallenge)
    {
        var hash = SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier));
        var computed = Convert.ToBase64String(hash).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(computed),
            Encoding.ASCII.GetBytes(expectedChallenge));
    }
}

public sealed class OAuthProtocolException(string error, string description) : Exception(description)
{
    public string Error { get; } = error;
    public string ErrorDescription { get; } = description;
}

public sealed class OAuthRegisterRequest
{
    [System.Text.Json.Serialization.JsonPropertyName("client_name")]
    public string? ClientName { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("redirect_uris")]
    public List<string>? RedirectUris { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("grant_types")]
    public List<string>? GrantTypes { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("response_types")]
    public List<string>? ResponseTypes { get; set; }

    [System.Text.Json.Serialization.JsonPropertyName("token_endpoint_auth_method")]
    public string? TokenEndpointAuthMethod { get; set; }
}

public sealed record OAuthRegisterResponse(
    [property: System.Text.Json.Serialization.JsonPropertyName("client_id")] string ClientId,
    [property: System.Text.Json.Serialization.JsonPropertyName("client_secret"),
               System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? ClientSecret,
    [property: System.Text.Json.Serialization.JsonPropertyName("client_name")] string ClientName,
    [property: System.Text.Json.Serialization.JsonPropertyName("redirect_uris")] IReadOnlyList<string> RedirectUris,
    [property: System.Text.Json.Serialization.JsonPropertyName("grant_types")] IReadOnlyList<string> GrantTypes,
    [property: System.Text.Json.Serialization.JsonPropertyName("response_types")] IReadOnlyList<string> ResponseTypes,
    [property: System.Text.Json.Serialization.JsonPropertyName("token_endpoint_auth_method")] string TokenEndpointAuthMethod,
    [property: System.Text.Json.Serialization.JsonPropertyName("client_id_issued_at")] long ClientIdIssuedAt);

public sealed record OAuthTokenResponse(
    [property: System.Text.Json.Serialization.JsonPropertyName("access_token")] string AccessToken,
    [property: System.Text.Json.Serialization.JsonPropertyName("token_type")] string TokenType,
    [property: System.Text.Json.Serialization.JsonPropertyName("expires_in")] int ExpiresIn,
    [property: System.Text.Json.Serialization.JsonPropertyName("refresh_token")] string RefreshToken,
    [property: System.Text.Json.Serialization.JsonPropertyName("scope")] string Scope);
