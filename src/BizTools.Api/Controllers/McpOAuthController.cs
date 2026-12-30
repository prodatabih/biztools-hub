using System.Net;
using System.Text;
using BizTools.Api.Mcp;
using BizTools.Core.Contracts.Mcp;
using BizTools.Core.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;

namespace BizTools.Api.Controllers;

/// <summary>
/// OAuth 2.1 + PKCE endpointi za /mcp koji omogućavaju povezivanje bez instalacije iz
/// Google Gemini (web i mobitel), Claude (web i mobitel) i ChatGPT (web i mobitel).
/// </summary>
[ApiController]
[AllowAnonymous]
public sealed class McpOAuthController(
    McpOAuthService oauthService,
    UserManager<AppUser> userManager,
    SignInManager<AppUser> signInManager) : ControllerBase
{
    private string BaseUrl => $"{Request.Scheme}://{Request.Host}";

    [HttpGet("/.well-known/oauth-protected-resource")]
    [HttpGet("/.well-known/oauth-protected-resource/mcp")]
    [NoMcp("RFC 9728 javni OAuth metapodaci za otkrivanje /mcp servera.")]
    public IActionResult ProtectedResourceMetadata()
    {
        return Ok(new
        {
            resource = $"{BaseUrl}/mcp",
            authorization_servers = new[] { BaseUrl },
            bearer_methods_supported = new[] { "header" },
            scopes_supported = new[] { "mcp:access" }
        });
    }

    [HttpGet("/.well-known/oauth-authorization-server")]
    [HttpGet("/.well-known/openid-configuration")]
    [NoMcp("RFC 8414 javni OAuth 2.1 metapodaci autorizacijskog servera.")]
    public IActionResult AuthorizationServerMetadata()
    {
        return Ok(new
        {
            issuer = BaseUrl,
            authorization_endpoint = $"{BaseUrl}/oauth/authorize",
            token_endpoint = $"{BaseUrl}/oauth/token",
            registration_endpoint = $"{BaseUrl}/oauth/register",
            revocation_endpoint = $"{BaseUrl}/oauth/revoke",
            response_types_supported = new[] { "code" },
            grant_types_supported = new[] { "authorization_code", "refresh_token" },
            code_challenge_methods_supported = new[] { "S256" },
            token_endpoint_auth_methods_supported = new[] { "none", "client_secret_post", "client_secret_basic" },
            scopes_supported = new[] { "mcp:access" },
            client_id_metadata_document_supported = true
        });
    }

    [HttpPost("/oauth/register")]
    [NoMcp("RFC 7591 dinamička registracija OAuth klijenta za MCP.")]
    public async Task<IActionResult> Register([FromBody] OAuthRegisterRequest request, CancellationToken ct)
    {
        try
        {
            var registered = await oauthService.RegisterClientAsync(request, ct);
            return StatusCode(StatusCodes.Status201Created, registered);
        }
        catch (OAuthProtocolException ex)
        {
            return BadRequest(new { error = ex.Error, error_description = ex.ErrorDescription });
        }
    }

    [HttpGet("/oauth/authorize")]
    [NoMcp("OAuth 2.1 ekran za prijavu i odobrenje pristupa AI klijentu.")]
    public async Task<IActionResult> AuthorizeGet(
        [FromQuery(Name = "response_type")] string? responseType,
        [FromQuery(Name = "client_id")] string? clientId,
        [FromQuery(Name = "redirect_uri")] string? redirectUri,
        [FromQuery(Name = "code_challenge")] string? codeChallenge,
        [FromQuery(Name = "code_challenge_method")] string? codeChallengeMethod,
        [FromQuery(Name = "state")] string? state,
        [FromQuery(Name = "scope")] string? scope,
        [FromQuery(Name = "resource")] string? resource,
        CancellationToken ct)
    {
        if (!string.Equals(responseType, "code", StringComparison.Ordinal))
            return Content(RenderErrorPage("Neispravan OAuth zahtjev (podržan je samo response_type=code)."), "text/html; charset=utf-8");

        var client = await oauthService.ResolveAndValidateClientAsync(clientId ?? "", redirectUri ?? "", ct);
        if (client is null)
            return Content(RenderErrorPage("Nepoznat OAuth klijent ili neispravna povratna adresa (redirect_uri)."), "text/html; charset=utf-8");

        if (!string.Equals(codeChallengeMethod, "S256", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(codeChallenge))
            return Redirect(BuildErrorRedirect(redirectUri!, "invalid_request", "PKCE S256 je obavezan.", state));

        AppUser? signedInUser = null;
        if (User.Identity?.IsAuthenticated == true)
        {
            signedInUser = await userManager.GetUserAsync(User);
            if (signedInUser is not null && (!signedInUser.IsActive || signedInUser.MustChangePassword))
                signedInUser = null;
        }

        return Content(
            RenderConsentPage(
                clientName: client.ClientName,
                clientId: client.ClientId,
                redirectUri: redirectUri!,
                codeChallenge: codeChallenge!,
                codeChallengeMethod: codeChallengeMethod!,
                state: state ?? "",
                scope: string.IsNullOrWhiteSpace(scope) ? "mcp:access" : scope,
                resource: resource ?? "",
                signedInEmail: signedInUser?.Email,
                errorMessage: null),
            "text/html; charset=utf-8");
    }

    [HttpPost("/oauth/authorize")]
    [Consumes("application/x-www-form-urlencoded")]
    [NoMcp("OAuth 2.1 obrada odobrenja pristupa AI klijentu.")]
    public async Task<IActionResult> AuthorizePost(CancellationToken ct)
    {
        var form = await Request.ReadFormAsync(ct);
        var clientId = form["client_id"].ToString();
        var redirectUri = form["redirect_uri"].ToString();
        var codeChallenge = form["code_challenge"].ToString();
        var codeChallengeMethod = form["code_challenge_method"].ToString();
        var state = form["state"].ToString();
        var scope = form["scope"].ToString();
        var resource = form["resource"].ToString();
        var decision = form["decision"].ToString();

        var client = await oauthService.ResolveAndValidateClientAsync(clientId, redirectUri, ct);
        if (client is null)
            return Content(RenderErrorPage("Nepoznat OAuth klijent ili neispravna povratna adresa."), "text/html; charset=utf-8");

        if (string.Equals(decision, "deny", StringComparison.OrdinalIgnoreCase))
            return Redirect(BuildErrorRedirect(redirectUri, "access_denied", "Korisnik je odbio pristup.", state));

        AppUser? user = null;
        if (User.Identity?.IsAuthenticated == true)
        {
            user = await userManager.GetUserAsync(User);
        }

        if (user is null)
        {
            var email = form["email"].ToString().Trim();
            var password = form["password"].ToString();
            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
            {
                return Content(
                    RenderConsentPage(client.ClientName, client.ClientId, redirectUri, codeChallenge, codeChallengeMethod,
                        state, scope, resource, null, "Unesite e-mail adresu i lozinku."),
                    "text/html; charset=utf-8");
            }

            user = await userManager.FindByEmailAsync(email);
            if (user is null || !user.IsActive)
            {
                return Content(
                    RenderConsentPage(client.ClientName, client.ClientId, redirectUri, codeChallenge, codeChallengeMethod,
                        state, scope, resource, null, "Neispravna e-mail adresa ili lozinka."),
                    "text/html; charset=utf-8");
            }

            var check = await signInManager.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true);
            if (!check.Succeeded)
            {
                var err = check.IsLockedOut
                    ? "Nalog je privremeno zaključan zbog više neuspješnih pokušaja."
                    : "Neispravna e-mail adresa ili lozinka.";
                return Content(
                    RenderConsentPage(client.ClientName, client.ClientId, redirectUri, codeChallenge, codeChallengeMethod,
                        state, scope, resource, null, err),
                    "text/html; charset=utf-8");
            }

            if (user.MustChangePassword)
            {
                return Content(
                    RenderConsentPage(client.ClientName, client.ClientId, redirectUri, codeChallenge, codeChallengeMethod,
                        state, scope, resource, null, "Prije povezivanja AI klijenta prijavite se u BizTools i promijenite lozinku."),
                    "text/html; charset=utf-8");
            }
        }

        try
        {
            var code = await oauthService.CreateAuthorizationCodeAsync(
                user, client.ClientId, redirectUri, codeChallenge, codeChallengeMethod, scope, resource, ct);

            var query = new Dictionary<string, string?>
            {
                ["code"] = code,
                ["iss"] = BaseUrl
            };
            if (!string.IsNullOrEmpty(state))
                query["state"] = state;

            return Redirect(QueryHelpers.AddQueryString(redirectUri, query));
        }
        catch (OAuthProtocolException ex)
        {
            return Redirect(BuildErrorRedirect(redirectUri, ex.Error, ex.ErrorDescription, state));
        }
    }

    [HttpPost("/oauth/token")]
    [Consumes("application/x-www-form-urlencoded")]
    [NoMcp("OAuth 2.1 razmjena autorizacijskog koda ili refresh tokena za Bearer token.")]
    public async Task<IActionResult> Token(CancellationToken ct)
    {
        var form = await Request.ReadFormAsync(ct);
        var grantType = form["grant_type"].ToString();
        var clientId = form["client_id"].ToString();
        var clientSecret = form["client_secret"].ToString();

        // Podrži i HTTP Basic autentifikaciju klijenta (RFC 6749 §2.3.1)
        if (string.IsNullOrEmpty(clientSecret) &&
            Request.Headers.TryGetValue("Authorization", out var authHeader) &&
            authHeader.ToString().StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(authHeader.ToString()["Basic ".Length..].Trim()));
                var sep = decoded.IndexOf(':');
                if (sep > 0)
                {
                    if (string.IsNullOrEmpty(clientId)) clientId = Uri.UnescapeDataString(decoded[..sep]);
                    clientSecret = Uri.UnescapeDataString(decoded[(sep + 1)..]);
                }
            }
            catch { }
        }

        try
        {
            Response.Headers.CacheControl = "no-store";
            Response.Headers.Pragma = "no-cache";

            if (string.Equals(grantType, "authorization_code", StringComparison.Ordinal))
            {
                var resp = await oauthService.ExchangeAuthorizationCodeAsync(
                    code: form["code"].ToString(),
                    codeVerifier: form["code_verifier"].ToString(),
                    redirectUri: form["redirect_uri"].ToString(),
                    clientId: clientId,
                    clientSecret: clientSecret,
                    ct: ct);
                return Ok(resp);
            }

            if (string.Equals(grantType, "refresh_token", StringComparison.Ordinal))
            {
                var resp = await oauthService.RefreshAccessTokenAsync(
                    refreshToken: form["refresh_token"].ToString(),
                    clientId: clientId,
                    clientSecret: clientSecret,
                    ct: ct);
                return Ok(resp);
            }

            return BadRequest(new { error = "unsupported_grant_type", error_description = "Podržani su samo authorization_code i refresh_token." });
        }
        catch (OAuthProtocolException ex)
        {
            var status = ex.Error == "invalid_client" ? StatusCodes.Status401Unauthorized : StatusCodes.Status400BadRequest;
            return StatusCode(status, new { error = ex.Error, error_description = ex.ErrorDescription });
        }
    }

    [HttpPost("/oauth/revoke")]
    [Consumes("application/x-www-form-urlencoded")]
    [NoMcp("RFC 7009 opoziv OAuth pristupnog ili refresh tokena.")]
    public async Task<IActionResult> Revoke(CancellationToken ct)
    {
        var form = await Request.ReadFormAsync(ct);
        await oauthService.RevokeTokenAsync(form["token"].ToString(), ct);
        return Ok();
    }

    private static string BuildErrorRedirect(string redirectUri, string error, string description, string? state)
    {
        var query = new Dictionary<string, string?>
        {
            ["error"] = error,
            ["error_description"] = description
        };
        if (!string.IsNullOrEmpty(state))
            query["state"] = state;
        return QueryHelpers.AddQueryString(redirectUri, query);
    }

    private static string Enc(string value) => WebUtility.HtmlEncode(value);

    private static string RenderErrorPage(string message) => $$"""
        <!doctype html>
        <html lang="bs">
        <head>
          <meta charset="utf-8" />
          <meta name="viewport" content="width=device-width, initial-scale=1" />
          <title>BizTools — Greška povezivanja</title>
          <style>
            body { margin:0; font-family: system-ui, -apple-system, sans-serif; background:#f5f6f8; color:#181b20; display:flex; align-items:center; justify-content:center; min-height:100vh; padding:16px; }
            .card { background:#fff; border:1px solid #dcdfe4; border-radius:8px; max-width:440px; width:100%; padding:24px; }
            h1 { margin:0 0 8px; font-size:18px; }
            p { margin:0; font-size:14px; color:#525866; line-height:1.5; }
          </style>
        </head>
        <body>
          <div class="card">
            <h1>Povezivanje nije uspjelo</h1>
            <p>{{Enc(message)}}</p>
          </div>
        </body>
        </html>
        """;

    private static string RenderConsentPage(
        string clientName,
        string clientId,
        string redirectUri,
        string codeChallenge,
        string codeChallengeMethod,
        string state,
        string scope,
        string resource,
        string? signedInEmail,
        string? errorMessage)
    {
        var errorHtml = string.IsNullOrWhiteSpace(errorMessage)
            ? ""
            : $"<div class=\"err\">{Enc(errorMessage)}</div>";

        var authSection = signedInEmail is not null
            ? $"<div class=\"user-box\">Prijavljeni ste kao <strong>{Enc(signedInEmail)}</strong></div>"
            : """
              <div class="field">
                <label for="email">E-mail adresa</label>
                <input id="email" name="email" type="email" required autocomplete="email" placeholder="vas@email.ba" />
              </div>
              <div class="field">
                <label for="password">Lozinka</label>
                <input id="password" name="password" type="password" required autocomplete="current-password" />
              </div>
              """;

        var submitLabel = signedInEmail is not null ? "Dozvoli pristup" : "Prijavi se i dozvoli pristup";

        return $$"""
        <!doctype html>
        <html lang="bs">
        <head>
          <meta charset="utf-8" />
          <meta name="viewport" content="width=device-width, initial-scale=1" />
          <title>BizTools — Odobrenje pristupa</title>
          <style>
            * { box-sizing: border-box; }
            body { margin:0; font-family: system-ui, -apple-system, sans-serif; background:#f5f6f8; color:#181b20; display:flex; align-items:center; justify-content:center; min-height:100vh; padding:16px; }
            .card { background:#fff; border:1px solid #dcdfe4; border-radius:8px; max-width:440px; width:100%; overflow:hidden; }
            .head { padding:18px 22px; border-bottom:1px solid #e6e8ec; }
            .brand { font-size:17px; font-weight:700; }
            .sub { font-size:12px; color:#6b7280; margin-top:2px; }
            .body { padding:20px 22px; }
            h1 { margin:0 0 8px; font-size:16px; }
            p { margin:0 0 14px; font-size:13px; color:#4b5563; line-height:1.5; }
            .user-box { background:#eff6ff; border:1px solid #bfdbfe; color:#1e3a8a; padding:10px 12px; border-radius:6px; font-size:13px; margin-bottom:14px; }
            .err { background:#fef2f2; border:1px solid #fecaca; color:#991b1b; padding:10px 12px; border-radius:6px; font-size:13px; margin-bottom:14px; }
            .field { margin-bottom:12px; }
            label { display:block; font-size:12px; font-weight:600; margin-bottom:4px; color:#374151; }
            input { width:100%; padding:9px 11px; border:1px solid #cbd5e1; border-radius:6px; font-size:14px; }
            .actions { display:flex; gap:10px; margin-top:16px; }
            button { flex:1; padding:10px 14px; border-radius:6px; font-size:14px; font-weight:600; cursor:pointer; border:1px solid transparent; }
            .primary { background:#1d4ed8; color:#fff; }
            .primary:hover { background:#1e40af; }
            .secondary { background:#fff; color:#374151; border-color:#cbd5e1; }
            .secondary:hover { background:#f3f4f6; }
          </style>
        </head>
        <body>
          <div class="card">
            <div class="head">
              <div class="brand">BizTools</div>
              <div class="sub">Povezivanje AI asistenta · biztools.ba</div>
            </div>
            <div class="body">
              <h1>Odobriti pristup za {{Enc(clientName)}}?</h1>
              <p>Ovaj AI klijent će dobiti pristup vašim firmama, izvještajima i alatima sa istim pravima koja imate u BizTools aplikaciji. Pristup možete u svakom trenutku opozvati na ekranu „Pristup iz chata“.</p>
              {{errorHtml}}
              <form method="post" action="/oauth/authorize">
                <input type="hidden" name="client_id" value="{{Enc(clientId)}}" />
                <input type="hidden" name="redirect_uri" value="{{Enc(redirectUri)}}" />
                <input type="hidden" name="code_challenge" value="{{Enc(codeChallenge)}}" />
                <input type="hidden" name="code_challenge_method" value="{{Enc(codeChallengeMethod)}}" />
                <input type="hidden" name="state" value="{{Enc(state)}}" />
                <input type="hidden" name="scope" value="{{Enc(scope)}}" />
                <input type="hidden" name="resource" value="{{Enc(resource)}}" />
                {{authSection}}
                <div class="actions">
                  <button type="submit" name="decision" value="deny" class="secondary" formnovalidate>Odbij</button>
                  <button type="submit" name="decision" value="approve" class="primary">{{submitLabel}}</button>
                </div>
              </form>
            </div>
          </div>
        </body>
        </html>
        """;
    }
}
