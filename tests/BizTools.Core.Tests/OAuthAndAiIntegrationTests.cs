using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BizTools.Core.Infrastructure.Ai;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Xunit;

namespace BizTools.Core.Tests;

[Collection("PostgresCore")]
public sealed class OAuthAndAiIntegrationTests(PostgresCoreWebApplicationFactory factory)
{
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task McpOAuth21_FullPkceFlow_RefreshRotation_AndRevocation_WorksEndToEnd()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });

        // 1. Neautorizovani /mcp vraća 401 sa RFC 9728 WWW-Authenticate resource_metadata
        var unauthMcp = await SendMcpListToolsAsync(client, null);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthMcp.StatusCode);
        var wwwAuth = unauthMcp.Headers.WwwAuthenticate.ToString();
        Assert.Contains("resource_metadata=", wwwAuth);
        Assert.Contains("/.well-known/oauth-protected-resource/mcp", wwwAuth);

        // 2. RFC 9728 & RFC 8414 discovery
        var prm = await client.GetFromJsonAsync<JsonElement>("/.well-known/oauth-protected-resource/mcp");
        Assert.EndsWith("/mcp", prm.GetProperty("resource").GetString());

        var asm = await client.GetFromJsonAsync<JsonElement>("/.well-known/oauth-authorization-server");
        Assert.EndsWith("/oauth/authorize", asm.GetProperty("authorization_endpoint").GetString());
        Assert.EndsWith("/oauth/token", asm.GetProperty("token_endpoint").GetString());
        Assert.EndsWith("/oauth/register", asm.GetProperty("registration_endpoint").GetString());
        Assert.True(asm.GetProperty("client_id_metadata_document_supported").GetBoolean());

        // 3. RFC 7591 dinamička registracija klijenta (kao Gemini/Claude/ChatGPT)
        var redirectUri = "https://oauth-redirect.googleusercontent.com/r/test-callback";
        var regResp = await client.PostAsJsonAsync("/oauth/register", new
        {
            client_name = "Google Gemini Test",
            redirect_uris = new[] { redirectUri },
            token_endpoint_auth_method = "none"
        });
        Assert.Equal(HttpStatusCode.Created, regResp.StatusCode);
        var regJson = await regResp.Content.ReadFromJsonAsync<JsonElement>();
        var clientId = regJson.GetProperty("client_id").GetString()!;
        Assert.StartsWith("bt_cli_", clientId);

        // 4. PKCE S256 priprema + GET /oauth/authorize (prikazuje formu prijave i odobrenja)
        var codeVerifier = "verifikator_za_pkce_s256_test_1234567890abcdef1234567890";
        var codeChallenge = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier)))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

        var authUrl = QueryHelpers.AddQueryString("/oauth/authorize", new Dictionary<string, string?>
        {
            ["response_type"] = "code",
            ["client_id"] = clientId,
            ["redirect_uri"] = redirectUri,
            ["code_challenge"] = codeChallenge,
            ["code_challenge_method"] = "S256",
            ["state"] = "state_xyz_123",
            ["scope"] = "mcp:access"
        });
        var authGet = await client.GetAsync(authUrl);
        Assert.Equal(HttpStatusCode.OK, authGet.StatusCode);
        var html = await authGet.Content.ReadAsStringAsync();
        Assert.Contains("Google Gemini Test", html);

        var adminPwd = await EnsureAdminPasswordReadyAsync();

        // 5. POST /oauth/authorize sa kredencijalima administratora -> 302 sa code i state
        var authPost = await client.PostAsync("/oauth/authorize", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = clientId,
            ["redirect_uri"] = redirectUri,
            ["code_challenge"] = codeChallenge,
            ["code_challenge_method"] = "S256",
            ["state"] = "state_xyz_123",
            ["scope"] = "mcp:access",
            ["decision"] = "approve",
            ["email"] = "admin@biztools.ba",
            ["password"] = adminPwd
        }));
        Assert.Equal(HttpStatusCode.Found, authPost.StatusCode);
        var location = authPost.Headers.Location!;
        var query = QueryHelpers.ParseQuery(location.Query);
        Assert.Equal("state_xyz_123", query["state"].ToString());
        var code = query["code"].ToString();
        Assert.False(string.IsNullOrWhiteSpace(code));

        // 6. Razmjena autorizacijskog koda uz PKCE S256 verifikaciju
        var tokenResp = await client.PostAsync("/oauth/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["code_verifier"] = codeVerifier,
            ["redirect_uri"] = redirectUri,
            ["client_id"] = clientId
        }));
        Assert.Equal(HttpStatusCode.OK, tokenResp.StatusCode);
        var tokenJson = await tokenResp.Content.ReadFromJsonAsync<JsonElement>();
        var accessToken = tokenJson.GetProperty("access_token").GetString()!;
        var refreshToken = tokenJson.GetProperty("refresh_token").GetString()!;
        Assert.StartsWith("bt_oauth_", accessToken);
        Assert.StartsWith("bt_ref_", refreshToken);

        // 7. Poziv /mcp sa izdatim OAuth Bearer tokenom uspijeva!
        var mcpResp = await SendMcpListToolsAsync(client, accessToken);
        Assert.Equal(HttpStatusCode.OK, mcpResp.StatusCode);
        var mcpBody = await mcpResp.Content.ReadAsStringAsync();
        Assert.Contains("ko_sam_ja", mcpBody);

        // 8. Refresh token rotacija izdaje novi par tokena
        var refreshResp = await client.PostAsync("/oauth/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
            ["client_id"] = clientId
        }));
        Assert.Equal(HttpStatusCode.OK, refreshResp.StatusCode);
        var refreshedJson = await refreshResp.Content.ReadFromJsonAsync<JsonElement>();
        var newAccessToken = refreshedJson.GetProperty("access_token").GetString()!;
        Assert.NotEqual(accessToken, newAccessToken);

        // 9. Opoziv tokena (RFC 7009) odmah onemogućava /mcp
        var revokeResp = await client.PostAsync("/oauth/revoke", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["token"] = newAccessToken
        }));
        Assert.Equal(HttpStatusCode.OK, revokeResp.StatusCode);

        var afterRevoke = await SendMcpListToolsAsync(client, newAccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, afterRevoke.StatusCode);
    }

    [Fact]
    public async Task AiSettingsAndBuiltInChat_EncryptsApiKeyMasksResponseAndManagesSessions()
    {
        var adminPwd = await EnsureAdminPasswordReadyAsync();

        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });

        // Prijava administratora
        var loginResp = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = "admin@biztools.ba",
            password = adminPwd,
            rememberMe = false
        });
        Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);

        // 0. Dohvatanje aktivnih modela za Gemini bez ključa vraća trenutnu listu aktivnih modela (bez ugašenih 2.5 modela)
        var modelsResp = await client.PostAsJsonAsync("/api/v1/admin/ai-settings/models", new
        {
            provider = "Gemini",
            apiKey = (string?)null,
            baseUrl = (string?)null
        });
        Assert.Equal(HttpStatusCode.OK, modelsResp.StatusCode);
        var modelsJson = await modelsResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(modelsJson.GetProperty("ok").GetBoolean());
        var modelIds = modelsJson.GetProperty("models").EnumerateArray()
            .Select(m => m.GetProperty("id").GetString())
            .ToList();
        Assert.Contains("gemini-helium", modelIds);
        Assert.DoesNotContain("gemini-2.5-flash", modelIds);

        // 1. Sačuvaj Gemini postavke sa testnim ključem -> ključ se šifruje i vraća maskiran
        var saveResp = await client.PutAsJsonAsync("/api/v1/admin/ai-settings", new SaveAiSettingsRequest(
            Provider: "Gemini",
            ApiKey: "AIzaSyTestSecretKey1234567890ABCD",
            ClearApiKey: false,
            Model: "gemini-helium",
            BaseUrl: null,
            IsChatEnabled: true,
            DailyMessageLimitPerUser: 75));
        Assert.Equal(HttpStatusCode.OK, saveResp.StatusCode);
        var saved = await saveResp.Content.ReadFromJsonAsync<AiSettingsDto>(JsonOpts);
        Assert.NotNull(saved);
        Assert.Equal("Gemini", saved!.Provider);
        Assert.Equal("gemini-helium", saved.Model);
        Assert.True(saved.HasSavedApiKey);
        Assert.Equal("••••••ABCD", saved.ApiKeyMasked);
        Assert.Equal(75, saved.DailyMessageLimitPerUser);
        Assert.True(saved.IsEffectiveConfigured);

        // Raw JSON nikada ne smije sadržati puni ključ
        var rawGet = await client.GetStringAsync("/api/v1/admin/ai-settings");
        Assert.DoesNotContain("AIzaSyTestSecretKey", rawGet);

        // 2. Status ugrađenog AI asistenta prikazuje dostupne read-only alate
        var status = await client.GetFromJsonAsync<JsonElement>("/api/v1/ai/chat/status");
        Assert.True(status.GetProperty("isConfigured").GetBoolean());
        Assert.True(status.GetProperty("availableReadToolsCount").GetInt32() > 10);

        // 3. Kreiranje, čitanje i brisanje sesije razgovora
        var createResp = await client.PostAsJsonAsync("/api/v1/ai/chat/sessions", new { title = "Test sesija" });
        Assert.Equal(HttpStatusCode.OK, createResp.StatusCode);
        var created = await createResp.Content.ReadFromJsonAsync<JsonElement>();
        var sessionId = created.GetProperty("id").GetString()!;

        var list = await client.GetFromJsonAsync<JsonElement>("/api/v1/ai/chat/sessions");
        Assert.Contains(list.EnumerateArray(), x => x.GetProperty("id").GetString() == sessionId);

        var delResp = await client.DeleteAsync($"/api/v1/ai/chat/sessions/{sessionId}");
        Assert.Equal(HttpStatusCode.NoContent, delResp.StatusCode);

        // 4. Očisti testni ključ nazad na Mock da ne utiče na druge testove
        await client.PutAsJsonAsync("/api/v1/admin/ai-settings", new SaveAiSettingsRequest(
            Provider: "Mock",
            ApiKey: null,
            ClearApiKey: true,
            Model: null,
            BaseUrl: null,
            IsChatEnabled: true,
            DailyMessageLimitPerUser: 100));
    }

    private async Task<string> EnsureAdminPasswordReadyAsync()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });

        var tryNew = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = "admin@biztools.ba",
            password = "AdminNova123!",
            rememberMe = false
        });
        if (tryNew.StatusCode == HttpStatusCode.OK)
            return "AdminNova123!";

        var tryInitial = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = "admin@biztools.ba",
            password = "AdminTest123!",
            rememberMe = false
        });
        Assert.Equal(HttpStatusCode.OK, tryInitial.StatusCode);

        var ch = await client.PostAsJsonAsync("/api/v1/auth/change-password", new
        {
            currentPassword = "AdminTest123!",
            newPassword = "AdminNova123!"
        });
        Assert.Equal(HttpStatusCode.OK, ch.StatusCode);
        return "AdminNova123!";
    }

    private static async Task<HttpResponseMessage> SendMcpListToolsAsync(HttpClient client, string? bearer)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/mcp");
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        if (!string.IsNullOrEmpty(bearer))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);

        req.Content = new StringContent(
            JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method = "tools/list", @params = new { } }),
            Encoding.UTF8,
            "application/json");
        return await client.SendAsync(req);
    }
}
