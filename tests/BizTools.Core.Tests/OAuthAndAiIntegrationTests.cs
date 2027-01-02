using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BizTools.Core.Infrastructure.Ai;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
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

    [Fact]
    public async Task PerTenantAiSettings_HierarchyAndSharedPlatformToggle_WorksEndToEnd()
    {
        var adminPwd = await EnsureAdminPasswordReadyAsync();
        using var adminClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });

        var loginResp = await adminClient.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = "admin@biztools.ba",
            password = adminPwd,
            rememberMe = false
        });
        Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);

        try
        {
            // 1. Glavni admin postavi zajednički AI platforme
            var saveGlobal = await adminClient.PutAsJsonAsync("/api/v1/admin/ai-settings", new SaveAiSettingsRequest(
                Provider: "Gemini",
                ApiKey: "AIzaSySharedPlatformKey999900001111",
                ClearApiKey: false,
                Model: "gemini-helium",
                BaseUrl: null,
                IsChatEnabled: true,
                DailyMessageLimitPerUser: 100));
            Assert.Equal(HttpStatusCode.OK, saveGlobal.StatusCode);

            // 2. Nova firma po defaultu NEMA pravo na zajednički AI niti vlastiti ključ
            var codeSuffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
            var createTenant = await adminClient.PostAsJsonAsync("/api/v1/tenants", new
            {
                code = $"AIT{codeSuffix}",
                name = $"AI Test Firma {codeSuffix} d.o.o.",
                taxIdJib = $"420091{Random.Shared.Next(1000000, 9999999)}",
                jurisdiction = "FBiH",
                sizeCategory = "Small",
                isVatPayer = true,
                currency = "BAM"
            });
            Assert.Equal(HttpStatusCode.Created, createTenant.StatusCode);
            var tenantJson = await createTenant.Content.ReadFromJsonAsync<JsonElement>();
            var tenantId = tenantJson.GetProperty("id").GetGuid();

            var initialSettings = await adminClient.GetFromJsonAsync<TenantAiSettingsDto>(
                $"/api/v1/tenants/{tenantId}/ai-settings", JsonOpts);
            Assert.NotNull(initialSettings);
            Assert.False(initialSettings!.AllowSharedPlatformAi);
            Assert.True(initialSettings.CanManageSharedPlatformAi);
            Assert.True(initialSettings.SharedPlatformAiAvailable);
            Assert.False(initialSettings.IsEffectiveConfigured);
            Assert.Equal("TenantNotConfigured", initialSettings.EffectiveSource);

            var initialStatus = await adminClient.GetFromJsonAsync<JsonElement>(
                $"/api/v1/ai/chat/status?tenantId={tenantId}");
            Assert.False(initialStatus.GetProperty("isConfigured").GetBoolean());
            Assert.Equal("TenantNotConfigured", initialStatus.GetProperty("source").GetString());

            // 3. Glavni admin odobri zajednički AI ovoj firmi -> postaje SharedPlatform
            var enableShared = await adminClient.PutAsJsonAsync(
                $"/api/v1/tenants/{tenantId}/ai-settings",
                new SaveTenantAiSettingsRequest(
                    Provider: "Mock",
                    ApiKey: null,
                    ClearApiKey: false,
                    Model: null,
                    BaseUrl: null,
                    IsChatEnabled: true,
                    AllowSharedPlatformAi: true));
            Assert.Equal(HttpStatusCode.OK, enableShared.StatusCode);
            var sharedDto = await enableShared.Content.ReadFromJsonAsync<TenantAiSettingsDto>(JsonOpts);
            Assert.True(sharedDto!.AllowSharedPlatformAi);
            Assert.True(sharedDto.IsEffectiveConfigured);
            Assert.Equal("SharedPlatform", sharedDto.EffectiveSource);
            Assert.Equal("Gemini", sharedDto.EffectiveProvider);

            var sharedStatus = await adminClient.GetFromJsonAsync<JsonElement>(
                $"/api/v1/ai/chat/status?tenantId={tenantId}");
            Assert.True(sharedStatus.GetProperty("isConfigured").GetBoolean());
            Assert.Equal("SharedPlatform", sharedStatus.GetProperty("source").GetString());

            // 4. Firma unese vlastiti API ključ -> ima prioritet nad zajedničkim AI
            var saveOwn = await adminClient.PutAsJsonAsync(
                $"/api/v1/tenants/{tenantId}/ai-settings",
                new SaveTenantAiSettingsRequest(
                    Provider: "OpenAI",
                    ApiKey: "sk-tenant-own-secret-key-123456WXYZ",
                    ClearApiKey: false,
                    Model: "gpt-4.1-mini",
                    BaseUrl: null,
                    IsChatEnabled: true,
                    AllowSharedPlatformAi: true));
            Assert.Equal(HttpStatusCode.OK, saveOwn.StatusCode);
            var ownDto = await saveOwn.Content.ReadFromJsonAsync<TenantAiSettingsDto>(JsonOpts);
            Assert.True(ownDto!.HasSavedApiKey);
            Assert.Equal("••••••WXYZ", ownDto.ApiKeyMasked);
            Assert.Equal("Tenant", ownDto.EffectiveSource);
            Assert.Equal("OpenAI", ownDto.EffectiveProvider);
            Assert.Equal("gpt-4.1-mini", ownDto.EffectiveModel);

            var rawTenantJson = await adminClient.GetStringAsync($"/api/v1/tenants/{tenantId}/ai-settings");
            Assert.DoesNotContain("sk-tenant-own-secret", rawTenantJson);

            var ownStatus = await adminClient.GetFromJsonAsync<JsonElement>(
                $"/api/v1/ai/chat/status?tenantId={tenantId}");
            Assert.True(ownStatus.GetProperty("isConfigured").GetBoolean());
            Assert.Equal("Tenant", ownStatus.GetProperty("source").GetString());
            Assert.Equal("OpenAI", ownStatus.GetProperty("provider").GetString());
        }
        finally
        {
            await adminClient.PutAsJsonAsync("/api/v1/admin/ai-settings", new SaveAiSettingsRequest(
                Provider: "Mock",
                ApiKey: null,
                ClearApiKey: true,
                Model: null,
                BaseUrl: null,
                IsChatEnabled: true,
                DailyMessageLimitPerUser: 100));
        }
    }

    [Fact]
    public async Task ThreeTierAdminHierarchy_CompanyAdminIsolation_AiRbac_AndMcpTokenIsolation_WorkEndToEnd()
    {
        var adminPwd = await EnsureAdminPasswordReadyAsync();
        using var globalAdminClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });

        var globalLogin = await globalAdminClient.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = "admin@biztools.ba",
            password = adminPwd,
            rememberMe = false
        });
        Assert.Equal(HttpStatusCode.OK, globalLogin.StatusCode);

        var suffix = Guid.NewGuid().ToString("N")[..6].ToLowerInvariant();

        // 1. Glavni administrator otvara tuđu firmu (koju Administrator firme NE smije vidjeti ni dodjeljivati)
        var foreignTenantResp = await globalAdminClient.PostAsJsonAsync("/api/v1/tenants", new
        {
            code = $"TUD{suffix.ToUpperInvariant()}",
            name = $"Tuđa Firma {suffix} d.o.o.",
            taxIdJib = $"420088{Random.Shared.Next(1000000, 9999999)}",
            jurisdiction = "FBiH",
            sizeCategory = "Small",
            isVatPayer = true,
            currency = "BAM"
        });
        Assert.Equal(HttpStatusCode.Created, foreignTenantResp.StatusCode);
        var foreignTenantId = (await foreignTenantResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var globalUsers = await globalAdminClient.GetFromJsonAsync<JsonElement>("/api/v1/admin/users");
        var globalAdminId = globalUsers.EnumerateArray()
            .First(u => u.GetProperty("email").GetString() == "admin@biztools.ba")
            .GetProperty("id").GetGuid();

        // 2. Glavni administrator kreira Administratora firme
        var companyAdminEmail = $"adm.firme.{suffix}@test.ba";
        var createCompanyAdmin = await globalAdminClient.PostAsJsonAsync("/api/v1/admin/users", new
        {
            email = companyAdminEmail,
            fullName = "Administrator Agencije",
            temporaryPassword = "TempPassword123!",
            roles = new[] { "Administrator firme" },
            maxTenantsAllowed = 5
        });
        Assert.Equal(HttpStatusCode.OK, createCompanyAdmin.StatusCode);

        // 3. Prijava Administratora firme i promjena privremene lozinke
        using var companyAdminClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        var caLogin = await companyAdminClient.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = companyAdminEmail,
            password = "TempPassword123!",
            rememberMe = false
        });
        Assert.Equal(HttpStatusCode.OK, caLogin.StatusCode);
        var caChangePwd = await companyAdminClient.PostAsJsonAsync("/api/v1/auth/change-password", new
        {
            currentPassword = "TempPassword123!",
            newPassword = "NovaLozinka123!"
        });
        Assert.Equal(HttpStatusCode.OK, caChangePwd.StatusCode);

        // 4. Administrator firme otvara vlastitu firmu
        var ownTenantResp = await companyAdminClient.PostAsJsonAsync("/api/v1/tenants", new
        {
            code = $"AG{suffix.ToUpperInvariant()}",
            name = $"Agencija {suffix} d.o.o.",
            taxIdJib = $"420077{Random.Shared.Next(1000000, 9999999)}",
            jurisdiction = "FBiH",
            sizeCategory = "Small",
            isVatPayer = true,
            currency = "BAM"
        });
        Assert.Equal(HttpStatusCode.Created, ownTenantResp.StatusCode);
        var ownTenantId = (await ownTenantResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // 5. Administrator firme NE može dirati globalni AI niti uključiti zajednički AI za svoju firmu (403), ali može unijeti vlastiti ključ
        var globalAiAttempt = await companyAdminClient.GetAsync("/api/v1/admin/ai-settings");
        Assert.Equal(HttpStatusCode.Forbidden, globalAiAttempt.StatusCode);

        var caAiGet = await companyAdminClient.GetFromJsonAsync<TenantAiSettingsDto>(
            $"/api/v1/tenants/{ownTenantId}/ai-settings", JsonOpts);
        Assert.False(caAiGet!.CanManageSharedPlatformAi);

        var toggleSharedAttempt = await companyAdminClient.PutAsJsonAsync(
            $"/api/v1/tenants/{ownTenantId}/ai-settings",
            new SaveTenantAiSettingsRequest(
                Provider: "Mock",
                ApiKey: null,
                ClearApiKey: false,
                Model: null,
                BaseUrl: null,
                IsChatEnabled: true,
                AllowSharedPlatformAi: true));
        Assert.Equal(HttpStatusCode.Forbidden, toggleSharedAttempt.StatusCode);

        var saveOwnFirmKey = await companyAdminClient.PutAsJsonAsync(
            $"/api/v1/tenants/{ownTenantId}/ai-settings",
            new SaveTenantAiSettingsRequest(
                Provider: "Gemini",
                ApiKey: "AIzaSyAgencijaOwnKey9876543210EFGH",
                ClearApiKey: false,
                Model: "gemini-helium",
                BaseUrl: null,
                IsChatEnabled: true,
                AllowSharedPlatformAi: null));
        Assert.Equal(HttpStatusCode.OK, saveOwnFirmKey.StatusCode);

        // 6. Administrator firme vidi samo dozvoljene niže uloge i ne može eskalirati privilegije
        var caRoles = await companyAdminClient.GetFromJsonAsync<JsonElement>("/api/v1/admin/roles");
        var roleNames = caRoles.EnumerateArray().Select(r => r.GetProperty("name").GetString()).ToList();
        Assert.Contains("Računovođa", roleNames);
        Assert.DoesNotContain("Administrator", roleNames);
        Assert.DoesNotContain("Administrator firme", roleNames);

        var escalateAdmin = await companyAdminClient.PostAsJsonAsync("/api/v1/admin/users", new
        {
            email = $"eskalacija.{suffix}@test.ba",
            fullName = "Pokušaj Eskalacije",
            temporaryPassword = "TempPassword123!",
            roles = new[] { "Administrator" },
            maxTenantsAllowed = 1
        });
        Assert.Equal(HttpStatusCode.Forbidden, escalateAdmin.StatusCode);

        var escalateCompanyAdmin = await companyAdminClient.PostAsJsonAsync("/api/v1/admin/users", new
        {
            email = $"eskalacija2.{suffix}@test.ba",
            fullName = "Pokušaj Eskalacije 2",
            temporaryPassword = "TempPassword123!",
            roles = new[] { "Administrator firme" },
            maxTenantsAllowed = 1
        });
        Assert.Equal(HttpStatusCode.Forbidden, escalateCompanyAdmin.StatusCode);

        // 7. Administrator firme kreira svog korisnika i veže ga za svoju firmu (tuđa firma -> 403, tuđi korisnik -> 403)
        var staffEmail = $"racunovodja.{suffix}@test.ba";
        var createStaff = await companyAdminClient.PostAsJsonAsync("/api/v1/admin/users", new
        {
            email = staffEmail,
            fullName = "Računovođa Agencije",
            temporaryPassword = "TempPassword123!",
            roles = new[] { "Računovođa" },
            maxTenantsAllowed = 0
        });
        Assert.Equal(HttpStatusCode.OK, createStaff.StatusCode);
        var staffId = (await createStaff.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var caUsers = await companyAdminClient.GetFromJsonAsync<JsonElement>("/api/v1/admin/users");
        var caUserEmails = caUsers.EnumerateArray().Select(u => u.GetProperty("email").GetString()).ToList();
        Assert.Contains(staffEmail, caUserEmails);
        Assert.DoesNotContain("admin@biztools.ba", caUserEmails);

        var assignOwn = await companyAdminClient.PostAsJsonAsync($"/api/v1/admin/users/{staffId}/tenants", new
        {
            tenantId = ownTenantId,
            accessLevel = "Full"
        });
        Assert.Equal(HttpStatusCode.NoContent, assignOwn.StatusCode);

        var assignForeign = await companyAdminClient.PostAsJsonAsync($"/api/v1/admin/users/{staffId}/tenants", new
        {
            tenantId = foreignTenantId,
            accessLevel = "Full"
        });
        Assert.Equal(HttpStatusCode.Forbidden, assignForeign.StatusCode);

        var updateGlobalAttempt = await companyAdminClient.PutAsJsonAsync($"/api/v1/admin/users/{globalAdminId}", new
        {
            fullName = "Pokušaj Izmjene",
            isActive = true,
            mustChangePassword = false,
            maxTenantsAllowed = 10,
            roles = new[] { "Računovođa" },
            permissionOverrides = Array.Empty<object>()
        });
        Assert.Equal(HttpStatusCode.Forbidden, updateGlobalAttempt.StatusCode);

        // 8. Lični MCP tokeni i RBAC u AI asistentu za krajnjeg korisnika (Računovođa)
        var caTokenResp = await companyAdminClient.PostAsJsonAsync("/api/v1/mcp/tokens", new { name = "Token Admina Firme" });
        Assert.Equal(HttpStatusCode.OK, caTokenResp.StatusCode);
        var caTokenId = (await caTokenResp.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("token").GetProperty("id").GetGuid();

        using var staffClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        var staffLogin = await staffClient.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = staffEmail,
            password = "TempPassword123!",
            rememberMe = false
        });
        Assert.Equal(HttpStatusCode.OK, staffLogin.StatusCode);
        var staffChPwd = await staffClient.PostAsJsonAsync("/api/v1/auth/change-password", new
        {
            currentPassword = "TempPassword123!",
            newPassword = "StaffPassword123!"
        });
        Assert.Equal(HttpStatusCode.OK, staffChPwd.StatusCode);

        // AI asistent RBAC: vlastita firma 200 OK (Tenant source), tuđa firma 404 NotFound (TenantScopeGuard ne otkriva postojanje tuđe firme)
        var ownAiStatus = await staffClient.GetAsync($"/api/v1/ai/chat/status?tenantId={ownTenantId}");
        Assert.Equal(HttpStatusCode.OK, ownAiStatus.StatusCode);
        var ownAiStatusJson = await ownAiStatus.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(ownAiStatusJson.GetProperty("isConfigured").GetBoolean());
        Assert.Equal("Tenant", ownAiStatusJson.GetProperty("source").GetString());

        var foreignAiStatus = await staffClient.GetAsync($"/api/v1/ai/chat/status?tenantId={foreignTenantId}");
        Assert.Equal(HttpStatusCode.NotFound, foreignAiStatus.StatusCode);

        var foreignSession = await staffClient.PostAsJsonAsync("/api/v1/ai/chat/sessions", new
        {
            tenantId = foreignTenantId,
            title = "Neovlaštena sesija"
        });
        Assert.Equal(HttpStatusCode.NotFound, foreignSession.StatusCode);

        // Lični MCP tokeni: korisnik vidi i upravlja isključivo svojim tokenima; /mcp poštuje njegova prava
        var staffTokenResp = await staffClient.PostAsJsonAsync("/api/v1/mcp/tokens", new { name = "Moj Gemini Token" });
        Assert.Equal(HttpStatusCode.OK, staffTokenResp.StatusCode);
        var staffTokenJson = await staffTokenResp.Content.ReadFromJsonAsync<JsonElement>();
        var staffPlainToken = staffTokenJson.GetProperty("plaintextToken").GetString()!;

        var staffTokensList = await staffClient.GetFromJsonAsync<JsonElement>("/api/v1/mcp/tokens?allUsers=true");
        var listedIds = staffTokensList.EnumerateArray().Select(t => t.GetProperty("id").GetGuid()).ToList();
        Assert.DoesNotContain(caTokenId, listedIds);

        var revokeForeignToken = await staffClient.DeleteAsync($"/api/v1/mcp/tokens/{caTokenId}");
        Assert.Equal(HttpStatusCode.NotFound, revokeForeignToken.StatusCode);

        // Poziv /mcp sa tokenom Računovođe prikazuje samo njegove alate (nema admin alata)
        var mcpToolsResp = await SendMcpListToolsAsync(staffClient, staffPlainToken);
        Assert.Equal(HttpStatusCode.OK, mcpToolsResp.StatusCode);
        var mcpToolsBody = await mcpToolsResp.Content.ReadAsStringAsync();
        Assert.Contains("ko_sam_ja", mcpToolsBody);
        Assert.DoesNotContain("kreiraj_korisnika", mcpToolsBody);
    }

    [Fact]
    public async Task ChatFileInbox_TokenizedUpload_BilansImportUploaded_AndFullChatTools_WorkEndToEnd()
    {
        var adminPwd = await EnsureAdminPasswordReadyAsync();
        using var adminClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });

        var loginResp = await adminClient.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = "admin@biztools.ba",
            password = adminPwd,
            rememberMe = false
        });
        Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);

        // 1. Ugrađeni AI asistent sada izlaže i alate za čitanje i alate za pisanje (Chat-First ERP)
        var chatStatus = await adminClient.GetFromJsonAsync<JsonElement>("/api/v1/ai/chat/status");
        Assert.True(chatStatus.GetProperty("availableReadToolsCount").GetInt32() > 10);
        Assert.True(chatStatus.GetProperty("availableWriteToolsCount").GetInt32() > 10);

        // 2. Kreiranje firme i fiskalnog perioda 2025
        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var tenantResp = await adminClient.PostAsJsonAsync("/api/v1/tenants", new
        {
            code = $"CF{suffix}",
            name = $"ChatFile Firma {suffix} d.o.o.",
            taxIdJib = $"420066{Random.Shared.Next(1000000, 9999999)}",
            jurisdiction = "FBiH",
            sizeCategory = "Small",
            isVatPayer = true,
            currency = "BAM"
        });
        Assert.Equal(HttpStatusCode.Created, tenantResp.StatusCode);
        var tenantId = (await tenantResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var periodResp = await adminClient.PostAsJsonAsync("/api/v1/bilans/periods", new
        {
            tenantId,
            year = 2025,
            month = 0
        });
        Assert.Equal(HttpStatusCode.Created, periodResp.StatusCode);
        var periodId = (await periodResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // 3. Kreiranje jednokratnog upload linka za vanjski chat (Gemini/ChatGPT/Claude)
        var linkResp = await adminClient.PostAsJsonAsync("/api/v1/chat-files/upload-link", new
        {
            tenantId,
            purposeHint = "Glavna knjiga 2025"
        });
        Assert.Equal(HttpStatusCode.OK, linkResp.StatusCode);
        var linkJson = await linkResp.Content.ReadFromJsonAsync<JsonElement>();
        var uploadUrl = linkJson.GetProperty("uploadUrl").GetString()!;
        Assert.Contains("/ucitaj-fajl/bt_up_", uploadUrl);
        Assert.InRange(linkJson.GetProperty("expiresInMinutes").GetInt32(), 55, 61);
        Assert.False(string.IsNullOrWhiteSpace(linkJson.GetProperty("expiresAtLocal").GetString()));
        var uploadToken = uploadUrl.Split("/ucitaj-fajl/", StringSplitOptions.RemoveEmptyEntries)[1];

        // 4. Neautorizovani klijent (telefon/browser) provjerava status i učitava CSV glavnu knjigu
        using var publicClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false
        });

        var tokenStatus = await publicClient.GetFromJsonAsync<JsonElement>($"/api/v1/public/chat-upload/{uploadToken}");
        Assert.True(tokenStatus.GetProperty("isValid").GetBoolean());
        Assert.False(tokenStatus.GetProperty("isConsumed").GetBoolean());
        Assert.InRange(tokenStatus.GetProperty("expiresInMinutes").GetInt32(), 55, 61);
        Assert.False(string.IsNullOrWhiteSpace(tokenStatus.GetProperty("expiresAtLocal").GetString()));

        var csvContent =
            "Konto;Naziv konta;Datum;Sifra partnera;Partner;Opis;Duguje;Potrazuje\n" +
            "2000;Ziro racun KM;2025-01-01;;;Pocetno stanje;10000.00;0.00\n" +
            "3000;Osnovni kapital;2025-01-01;;;Pocetno stanje;0.00;10000.00\n" +
            "2110;Kupci u zemlji;2025-03-15;K-1042;BINGO d.o.o. Tuzla;Faktura 1;2500.00;0.00\n" +
            "4320 - Dobavljaci u zemlji;;2025-03-16;4200123456789;ENERGOINVEST d.d.;Ulazna faktura;0.00;1500.00\n" +
            "2110;Kupci u zemlji;2025-03-18;ERP-998;;Faktura bez naziva partnera;500.00;0.00\n" +
            "6010;Prihodi od prodaje;2025-03-15;;;Faktura 1;0.00;3000.00\n";

        using var form = new MultipartFormDataContent();
        var fileBytes = new ByteArrayContent(Encoding.UTF8.GetBytes(csvContent));
        fileBytes.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
        form.Add(fileBytes, "file", "GlavnaKnjiga_2025.csv");

        var uploadResp = await publicClient.PostAsync($"/api/v1/public/chat-upload/{uploadToken}", form);
        Assert.Equal(HttpStatusCode.Created, uploadResp.StatusCode);
        var uploadedJson = await uploadResp.Content.ReadFromJsonAsync<JsonElement>();
        var fileId = uploadedJson.GetProperty("id").GetGuid();
        Assert.Equal("GlavnaKnjiga_2025.csv", uploadedJson.GetProperty("fileName").GetString());

        // Ponovni upload sa istim jednokratnim tokenom mora biti odbijen (409 Conflict)
        using var form2 = new MultipartFormDataContent();
        form2.Add(new ByteArrayContent(Encoding.UTF8.GetBytes(csvContent)), "file", "Drugi.csv");
        var replayResp = await publicClient.PostAsync($"/api/v1/public/chat-upload/{uploadToken}", form2);
        Assert.Equal(HttpStatusCode.Conflict, replayResp.StatusCode);

        // 5. Deterministički uvoz učitanog fajla kroz hibridni async import-uploaded endpoint
        var importResp = await adminClient.PostAsJsonAsync("/api/v1/bilans/ledger/import-uploaded", new
        {
            tenantId,
            fiscalPeriodId = periodId,
            fileId,
            replaceExisting = true,
            includesOpeningBalance = true,
            waitSeconds = 12
        });
        Assert.True(importResp.StatusCode is HttpStatusCode.OK or HttpStatusCode.Accepted);
        var jobJson = await importResp.Content.ReadFromJsonAsync<JsonElement>();
        var jobId = jobJson.GetProperty("jobId").GetGuid();
        jobJson = await WaitForImportJobAsync(adminClient, jobId, jobJson);
        Assert.Equal("Completed", jobJson.GetProperty("status").GetString());
        var summaryJson = jobJson.GetProperty("summary");
        Assert.Equal(6, summaryJson.GetProperty("importedCount").GetInt32());
        Assert.Equal(3, summaryJson.GetProperty("matchedCorePartnersCount").GetInt32());

        // Provjera liste poslova uvoza
        var jobsList = await adminClient.GetFromJsonAsync<JsonElement>($"/api/v1/bilans/import-jobs?tenantId={tenantId}");
        Assert.Contains(jobsList.EnumerateArray(), j => j.GetProperty("jobId").GetGuid() == jobId);

        // 5a. Provjera da su prepoznati NAZIVI konta upisani u Kontni plan firme (uključujući "4320 - Dobavljaci u zemlji")
        var accounts = await adminClient.GetFromJsonAsync<JsonElement>($"/api/v1/tenants/{tenantId}/accounts");
        var accList = accounts.EnumerateArray().ToList();
        var accMap = accList.ToDictionary(a => a.GetProperty("code").GetString()!, a => a.GetProperty("name").GetString()!);
        Assert.Equal("Ziro racun KM", accMap["2000"]);
        Assert.Equal("Kupci u zemlji", accMap["2110"]);
        Assert.Equal("Dobavljaci u zemlji", accMap["4320"]);

        // 5b. Provjera da su sva 3 partnera (naziv+šifra, JIB+naziv, samo šifra) automatski dodata u registar partnera
        var partners = await adminClient.GetFromJsonAsync<JsonElement>($"/api/v1/tenants/{tenantId}/partners");
        var partnerList = partners.EnumerateArray().ToList();
        Assert.Contains(partnerList, p =>
            p.GetProperty("name").GetString() == "BINGO d.o.o. Tuzla" &&
            p.GetProperty("externalErpCode").GetString() == "K-1042");
        Assert.Contains(partnerList, p =>
            p.GetProperty("name").GetString() == "ENERGOINVEST d.d." &&
            p.GetProperty("taxIdJib").GetString() == "4200123456789");
        Assert.Contains(partnerList, p =>
            p.GetProperty("name").GetString() == "Partner ERP-998" &&
            p.GetProperty("externalErpCode").GetString() == "ERP-998");

        // 5c. Provjera podesivog limita i X-Total-Count zaglavlja na kartici
        var limitedResp = await adminClient.GetAsync($"/api/v1/bilans/ledger?tenantId={tenantId}&fiscalPeriodId={periodId}&limit=2");
        Assert.Equal(HttpStatusCode.OK, limitedResp.StatusCode);
        Assert.Equal("6", limitedResp.Headers.GetValues("X-Total-Count").First());
        var limitedItems = await limitedResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, limitedItems.GetArrayLength());

        // 5d. Provjera propagacije izmjene naziva konta iz Kontnog plana na otvorene bruto bilanse
        var acc2110 = accList.First(a => a.GetProperty("code").GetString() == "2110");
        var acc2110Id = acc2110.GetProperty("id").GetGuid();
        var renameResp = await adminClient.PutAsJsonAsync($"/api/v1/tenants/{tenantId}/accounts/{acc2110Id}", new
        {
            code = "2110",
            name = "Kupci u zemlji — azuriran naziv",
            isSynthetic = acc2110.GetProperty("isSynthetic").GetBoolean(),
            isActive = true
        });
        Assert.Equal(HttpStatusCode.OK, renameResp.StatusCode);

        var tbAfterRename = await adminClient.GetFromJsonAsync<JsonElement>($"/api/v1/bilans/trial-balance?tenantId={tenantId}&fiscalPeriodId={periodId}");
        var line2110 = tbAfterRename.GetProperty("lines").EnumerateArray()
            .First(l => l.GetProperty("accountCode").GetString() == "2110");
        Assert.Equal("Kupci u zemlji — azuriran naziv", line2110.GetProperty("accountName").GetString());

        // Fajl u listi je sada označen kao obrađen (garantovano iz worker-a!)
        var myFiles = await adminClient.GetFromJsonAsync<JsonElement>($"/api/v1/chat-files?tenantId={tenantId}");
        var matched = myFiles.EnumerateArray().First(f => f.GetProperty("id").GetGuid() == fileId);
        Assert.Equal(JsonValueKind.String, matched.GetProperty("processedAt").ValueKind);

        // 6. Provjera da /mcp izlaže sve alate za fajlove, uvoz i provjeru statusa posla
        var mcpTokenResp = await adminClient.PostAsJsonAsync("/api/v1/mcp/tokens", new { name = "Token ChatFile Test" });
        Assert.Equal(HttpStatusCode.OK, mcpTokenResp.StatusCode);
        var plainToken = (await mcpTokenResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("plaintextToken").GetString()!;

        var mcpList = await SendMcpListToolsAsync(adminClient, plainToken);
        Assert.Equal(HttpStatusCode.OK, mcpList.StatusCode);
        var body = await mcpList.Content.ReadAsStringAsync();
        Assert.Contains("moji_ucitani_fajlovi", body);
        Assert.Contains("kreiraj_link_za_ucitavanje_fajla", body);
        Assert.Contains("obrisi_ucitani_fajl", body);
        Assert.Contains("uvezi_ucitanu_karticu_konta", body);
        Assert.Contains("uvezi_ucitani_bruto_bilans", body);
        Assert.Contains("status_uvoza", body);
        Assert.Contains("lista_uvoza_poslova", body);
    }

    [Fact]
    public async Task LargeLedgerImport_50000Rows_300Partners_Xlsx_AsyncJob_CompletesFastAndAccurately()
    {
        var adminPassword = await EnsureAdminPasswordReadyAsync();
        using var adminClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });

        var loginResp = await adminClient.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = "admin@biztools.ba",
            password = adminPassword,
            rememberMe = false
        });
        Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var tenantResp = await adminClient.PostAsJsonAsync("/api/v1/tenants", new
        {
            code = $"PERF-{suffix}",
            name = $"Benchmark 50K d.o.o. {suffix}",
            taxIdJib = "42" + Random.Shared.Next(100_000_000, 999_999_999) + "22",
            jurisdiction = "FBiH",
            sizeCategory = "Medium",
            isVatPayer = true,
            currency = "BAM"
        });
        Assert.Equal(HttpStatusCode.Created, tenantResp.StatusCode);
        var tenantId = (await tenantResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var periodResp = await adminClient.PostAsJsonAsync("/api/v1/bilans/periods", new
        {
            tenantId,
            year = 2026,
            month = 0
        });
        Assert.Equal(HttpStatusCode.Created, periodResp.StatusCode);
        var periodId = (await periodResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // Generiši realan 50.000-redni .xlsx fajl (300 partnera, 12 mjeseci + početno stanje, zaglavlje "Naziv" pored "Konto")
        const int targetRows = 50_000;
        const int partnerCount = 300;
        var xlsxBytes = BuildLargeLedgerXlsx(targetRows, partnerCount);

        var sw = Stopwatch.StartNew();
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(tenantId.ToString()), "tenantId");
        form.Add(new StringContent(periodId.ToString()), "fiscalPeriodId");
        form.Add(new StringContent("true"), "replaceExisting");
        form.Add(new StringContent("true"), "includesOpeningBalance");
        form.Add(new StringContent("15"), "waitSeconds");
        var fileContent = new ByteArrayContent(xlsxBytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        form.Add(fileContent, "file", "GlavnaKnjiga-50000.xlsx");

        var resp = await adminClient.PostAsync("/api/v1/bilans/ledger/upload-async", form);
        Assert.True(resp.StatusCode is HttpStatusCode.OK or HttpStatusCode.Accepted);
        var jobJson = await resp.Content.ReadFromJsonAsync<JsonElement>();
        var jobId = jobJson.GetProperty("jobId").GetGuid();
        var fileId = jobJson.GetProperty("fileId").GetGuid();

        jobJson = await WaitForImportJobAsync(adminClient, jobId, jobJson, maxWaitSeconds: 60);
        sw.Stop();

        Assert.Equal("Completed", jobJson.GetProperty("status").GetString());
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(25),
            $"50.000-redni XLSX uvoz je trajao {sw.Elapsed.TotalSeconds:F2}s (očekivano < 25s).");

        var summary = jobJson.GetProperty("summary");
        Assert.Equal(targetRows, summary.GetProperty("importedCount").GetInt32());
        Assert.Equal(partnerCount, summary.GetProperty("matchedCorePartnersCount").GetInt32());
        Assert.Equal(13, summary.GetProperty("generatedTrialBalancesCount").GetInt32());

        // Provjeri kumulativni runningBalance i X-Total-Count na kontu 2110
        var ledgerResp = await adminClient.GetAsync($"/api/v1/bilans/ledger?tenantId={tenantId}&fiscalPeriodId={periodId}&accountCode=2110&limit=5");
        Assert.Equal(HttpStatusCode.OK, ledgerResp.StatusCode);
        var totalFor2110 = int.Parse(ledgerResp.Headers.GetValues("X-Total-Count").First());
        Assert.True(totalFor2110 > 10_000);
        var sampleEntries = await ledgerResp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(5, sampleEntries.GetArrayLength());
        Assert.True(sampleEntries[0].GetProperty("runningBalance").GetDecimal() != 0m);

        // Provjeri da je plain "Naziv" kolona pored "Konto" registrovala naziv konta u Kontni plan
        var accounts = await adminClient.GetFromJsonAsync<JsonElement>($"/api/v1/tenants/{tenantId}/accounts");
        var accMap = accounts.EnumerateArray()
            .ToDictionary(a => a.GetProperty("code").GetString()!, a => a.GetProperty("name").GetString()!);
        Assert.Equal("Kupci u zemlji", accMap["2110"]);

        // Provjeri da je processedAt ažuriran na učitanom fajlu
        var myFiles = await adminClient.GetFromJsonAsync<JsonElement>($"/api/v1/chat-files?tenantId={tenantId}");
        var uploadedFile = myFiles.EnumerateArray().First(f => f.GetProperty("id").GetGuid() == fileId);
        Assert.Equal(JsonValueKind.String, uploadedFile.GetProperty("processedAt").ValueKind);
    }

    private static async Task<JsonElement> WaitForImportJobAsync(
        HttpClient client,
        Guid jobId,
        JsonElement initial,
        int maxWaitSeconds = 30)
    {
        var current = initial;
        var deadline = DateTimeOffset.UtcNow.AddSeconds(maxWaitSeconds);
        while (current.GetProperty("status").GetString() is "Queued" or "Running" && DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(250);
            current = await client.GetFromJsonAsync<JsonElement>($"/api/v1/bilans/import-jobs/{jobId}");
        }
        return current;
    }

    private static byte[] BuildLargeLedgerXlsx(int rowCount, int partnerCount)
    {
        using var ms = new MemoryStream();
        using (var doc = SpreadsheetDocument.Create(ms, SpreadsheetDocumentType.Workbook))
        {
            var wbPart = doc.AddWorkbookPart();
            wbPart.Workbook = new Workbook();
            var wsPart = wbPart.AddNewPart<WorksheetPart>();

            using (var writer = OpenXmlWriter.Create(wsPart))
            {
                writer.WriteStartElement(new Worksheet());
                writer.WriteStartElement(new SheetData());

                // Header (namjerno koristimo običan "Naziv" pored "Konto" za test detekcije!)
                WriteStringRow(writer, 1, ["Konto", "Naziv", "Datum", "Sifra partnera", "Partner", "Opis", "Duguje", "Potrazuje"]);

                // 2 reda početnog stanja (uravnoteženo)
                WriteLedgerRow(writer, 2, "2000", "Ziro racun KM", "2026-01-01", "", "", "Pocetno stanje", "500000.00", "0.00");
                WriteLedgerRow(writer, 3, "3000", "Osnovni kapital", "2026-01-01", "", "", "Pocetno stanje", "0.00", "500000.00");

                // Ostatak redova u parovima (2110 Duguje / 6010 Potražuje) kroz svih 12 mjeseci i 300 partnera
                var pairs = (rowCount - 2) / 2;
                uint excelRow = 4;
                for (var i = 0; i < pairs; i++)
                {
                    var month = (i % 12) + 1;
                    var day = (i % 28) + 1;
                    var dateStr = $"2026-{month:D2}-{day:D2}";
                    var pIdx = (i % partnerCount) + 1;
                    var pCode = $"P-{pIdx:D4}";
                    var pName = $"Partner {pIdx:D4} d.o.o.";
                    var amount = ((i % 90) + 10).ToString("F2", System.Globalization.CultureInfo.InvariantCulture);

                    WriteLedgerRow(writer, excelRow++, "2110", "Kupci u zemlji", dateStr, pCode, pName, $"Faktura {i + 1}", amount, "0.00");
                    WriteLedgerRow(writer, excelRow++, "6010", "Prihodi od prodaje", dateStr, "", "", $"Faktura {i + 1}", "0.00", amount);
                }

                writer.WriteEndElement(); // SheetData
                writer.WriteEndElement(); // Worksheet
            }

            var sheets = wbPart.Workbook.AppendChild(new Sheets());
            sheets.Append(new Sheet
            {
                Id = wbPart.GetIdOfPart(wsPart),
                SheetId = 1,
                Name = "GlavnaKnjiga"
            });
            wbPart.Workbook.Save();
        }
        return ms.ToArray();
    }

    private static void WriteStringRow(OpenXmlWriter writer, uint rowIndex, string[] values)
    {
        writer.WriteStartElement(new Row { RowIndex = rowIndex });
        for (var c = 0; c < values.Length; c++)
        {
            var cellRef = $"{(char)('A' + c)}{rowIndex}";
            writer.WriteStartElement(new Cell { CellReference = cellRef, DataType = CellValues.InlineString });
            writer.WriteStartElement(new InlineString());
            writer.WriteElement(new Text(values[c]));
            writer.WriteEndElement();
            writer.WriteEndElement();
        }
        writer.WriteEndElement();
    }

    private static void WriteLedgerRow(
        OpenXmlWriter writer,
        uint rowIndex,
        string konto,
        string naziv,
        string datum,
        string pCode,
        string pName,
        string opis,
        string duguje,
        string potrazuje)
    {
        writer.WriteStartElement(new Row { RowIndex = rowIndex });
        WriteInlineCell(writer, $"A{rowIndex}", konto);
        WriteInlineCell(writer, $"B{rowIndex}", naziv);
        WriteInlineCell(writer, $"C{rowIndex}", datum);
        if (pCode.Length > 0) WriteInlineCell(writer, $"D{rowIndex}", pCode);
        if (pName.Length > 0) WriteInlineCell(writer, $"E{rowIndex}", pName);
        WriteInlineCell(writer, $"F{rowIndex}", opis);
        WriteNumericCell(writer, $"G{rowIndex}", duguje);
        WriteNumericCell(writer, $"H{rowIndex}", potrazuje);
        writer.WriteEndElement();
    }

    private static void WriteInlineCell(OpenXmlWriter writer, string cellRef, string text)
    {
        writer.WriteStartElement(new Cell { CellReference = cellRef, DataType = CellValues.InlineString });
        writer.WriteStartElement(new InlineString());
        writer.WriteElement(new Text(text));
        writer.WriteEndElement();
        writer.WriteEndElement();
    }

    private static void WriteNumericCell(OpenXmlWriter writer, string cellRef, string num)
    {
        writer.WriteStartElement(new Cell { CellReference = cellRef });
        writer.WriteElement(new CellValue(num));
        writer.WriteEndElement();
    }

    [Fact]
    public async Task JurisdictionSchemas_PeriodsIsolation_AndChartTemplates_WorkForAllBihJurisdictions()
    {
        var adminPassword = await EnsureAdminPasswordReadyAsync();
        using var adminClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });

        var loginResp = await adminClient.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = "admin@biztools.ba",
            password = adminPassword,
            rememberMe = false
        });
        Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);

        // 1. Provjera da RS šablon kontnog okvira ima autentična RS/APIF konta klase 2 (201 Kupci, 240 Blagajna)
        var rsTemplates = await adminClient.GetFromJsonAsync<JsonElement>("/api/v1/regulatory/chart-templates?jurisdiction=RS");
        var rsTplMap = rsTemplates.EnumerateArray()
            .ToDictionary(t => t.GetProperty("accountCode").GetString()!, t => t.GetProperty("name").GetString()!);
        Assert.Contains("kupaca", rsTplMap["201"], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Blagajna", rsTplMap["240"], StringComparison.OrdinalIgnoreCase);
        Assert.False(rsTplMap.ContainsKey("200"));

        var fbihTemplates = await adminClient.GetFromJsonAsync<JsonElement>("/api/v1/regulatory/chart-templates?jurisdiction=FBiH");
        var fbihTplMap = fbihTemplates.EnumerateArray()
            .ToDictionary(t => t.GetProperty("accountCode").GetString()!, t => t.GetProperty("name").GetString()!);
        Assert.Contains("Blagajna", fbihTplMap["200"], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("kupaca", fbihTplMap["211"], StringComparison.OrdinalIgnoreCase);

        // 2. Kreiraj 3 firme (FBiH, RS, Brčko distrikt) i provjeri izolaciju perioda i zakonskih obrazaca
        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var cases = new (string Jurisdiction, string ExpectedSchema, string ExpectedAgency, string CashAccount)[]
        {
            ("FBiH", "FBIH_BS_2025", "FIA", "2000"),
            ("RS", "RS_BS_2025", "APIF", "2410"),
            ("BrckoDistrikt", "BD_BS_2025", "DFBD", "2000")
        };

        var createdTenants = new List<(Guid TenantId, Guid PeriodId, string Jurisdiction)>();

        foreach (var (jur, expectedSchema, expectedAgency, cashAcc) in cases)
        {
            var tResp = await adminClient.PostAsJsonAsync("/api/v1/tenants", new
            {
                code = $"J{jur[..2].ToUpperInvariant()}{suffix}",
                name = $"Test {jur} d.o.o. {suffix}",
                taxIdJib = "42" + Random.Shared.Next(100_000_000, 999_999_999) + "33",
                jurisdiction = jur,
                sizeCategory = "Small",
                isVatPayer = true,
                currency = "BAM"
            });
            Assert.Equal(HttpStatusCode.Created, tResp.StatusCode);
            var tid = (await tResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

            // Nova firma inicijalno ima 0 perioda (stroga izolacija — ne dijeli periode drugih firmi!)
            var initialPeriods = await adminClient.GetFromJsonAsync<JsonElement>($"/api/v1/bilans/periods?tenantId={tid}");
            Assert.Equal(0, initialPeriods.GetArrayLength());

            var pResp = await adminClient.PostAsJsonAsync("/api/v1/bilans/periods", new
            {
                tenantId = tid,
                year = 2026,
                month = 0
            });
            Assert.Equal(HttpStatusCode.Created, pResp.StatusCode);
            var pid = (await pResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
            createdTenants.Add((tid, pid, jur));

            // Uvezi uravnotežen bruto bilans za tu firmu
            var tbResp = await adminClient.PostAsJsonAsync("/api/v1/bilans/trial-balance/rows", new
            {
                tenantId = tid,
                fiscalPeriodId = pid,
                fileName = $"tb_{jur}.json",
                importMode = "Cumulative",
                rows = new[]
                {
                    new { accountCode = cashAcc, accountName = "Gotovina", openDebit = 0m, openCredit = 0m, periodDebit = 1000m, periodCredit = 0m, closeDebit = 1000m, closeCredit = 0m },
                    new { accountCode = "3000", accountName = "Osnovni kapital", openDebit = 0m, openCredit = 0m, periodDebit = 0m, periodCredit = 1000m, closeDebit = 0m, closeCredit = 1000m }
                }
            });
            Assert.Equal(HttpStatusCode.Created, tbResp.StatusCode);

            // Izračunaj Bilans stanja i provjeri da je šema tačno za datu jurisdikciju
            var stmt = await adminClient.GetFromJsonAsync<JsonElement>(
                $"/api/v1/bilans/reports/statement?tenantId={tid}&fiscalPeriodId={pid}&statementType=BalanceSheet");
            Assert.Equal(expectedSchema, stmt.GetProperty("schemaCode").GetString());
            Assert.True(stmt.GetProperty("isStatementBalanced").GetBoolean());

            // Sačuvaj nacrt i provjeri agencijski XML atribut
            var snapResp = await adminClient.PostAsJsonAsync("/api/v1/bilans/reports/snapshots", new
            {
                tenantId = tid,
                fiscalPeriodId = pid,
                statementType = "BalanceSheet"
            });
            Assert.Equal(HttpStatusCode.Created, snapResp.StatusCode);
            var snapId = (await snapResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

            var xml = await adminClient.GetStringAsync($"/api/v1/bilans/reports/snapshots/{snapId}/export/xml");
            Assert.Contains($"agencija=\"{expectedAgency}\"", xml);
            Assert.Contains($"sema=\"{expectedSchema}\"", xml);
        }

        // 3. Svaka firma vidi isključivo svoj 1 period (ne periode druge dvije firme)
        foreach (var (tid, pid, _) in createdTenants)
        {
            var list = await adminClient.GetFromJsonAsync<JsonElement>($"/api/v1/bilans/periods?tenantId={tid}");
            Assert.Equal(1, list.GetArrayLength());
            Assert.Equal(pid, list[0].GetProperty("id").GetGuid());
        }

        // 4. Promjena jurisdikcije postojeće firme (FBiH -> RS) odmah mijenja zakonsku AOP šemu
        var fbihTenant = createdTenants[0];
        var detail = await adminClient.GetFromJsonAsync<JsonElement>($"/api/v1/tenants/{fbihTenant.TenantId}");
        var updResp = await adminClient.PutAsJsonAsync($"/api/v1/tenants/{fbihTenant.TenantId}", new
        {
            code = detail.GetProperty("code").GetString(),
            name = detail.GetProperty("name").GetString(),
            taxIdJib = detail.GetProperty("taxIdJib").GetString(),
            jurisdiction = "RS",
            sizeCategory = "Small",
            isVatPayer = true,
            currency = "BAM",
            isVip = false,
            isActive = true
        });
        Assert.Equal(HttpStatusCode.OK, updResp.StatusCode);

        var stmtAfterChange = await adminClient.GetFromJsonAsync<JsonElement>(
            $"/api/v1/bilans/reports/statement?tenantId={fbihTenant.TenantId}&fiscalPeriodId={fbihTenant.PeriodId}&statementType=BalanceSheet");
        Assert.Equal("RS_BS_2025", stmtAfterChange.GetProperty("schemaCode").GetString());
    }

    [Fact]
    public async Task FiscalPeriodDelete_EmptyLockedWithDataAndMcp_WorksSafely()
    {
        var adminPassword = await EnsureAdminPasswordReadyAsync();
        using var adminClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });

        var loginResp = await adminClient.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = "admin@biztools.ba",
            password = adminPassword,
            rememberMe = false
        });
        Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);

        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var tResp = await adminClient.PostAsJsonAsync("/api/v1/tenants", new
        {
            code = $"DEL{suffix}",
            name = $"Delete Period Firma {suffix} d.o.o.",
            taxIdJib = "42" + Random.Shared.Next(100_000_000, 999_999_999) + "44",
            jurisdiction = "FBiH",
            sizeCategory = "Small",
            isVatPayer = true,
            currency = "BAM"
        });
        Assert.Equal(HttpStatusCode.Created, tResp.StatusCode);
        var tenantId = (await tResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // 1. Prazan otvoren period -> briše se odmah bez force
        var pEmptyResp = await adminClient.PostAsJsonAsync("/api/v1/bilans/periods", new { tenantId, year = 2027, month = 1 });
        Assert.Equal(HttpStatusCode.Created, pEmptyResp.StatusCode);
        var pEmptyId = (await pEmptyResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var delEmptyResp = await adminClient.DeleteAsync($"/api/v1/bilans/periods/{pEmptyId}");
        Assert.Equal(HttpStatusCode.OK, delEmptyResp.StatusCode);

        // 2. Zaključan period -> brisanje blokirano (412 PreconditionFailed)
        var pLockedResp = await adminClient.PostAsJsonAsync("/api/v1/bilans/periods", new { tenantId, year = 2027, month = 2 });
        var pLockedId = (await pLockedResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsync($"/api/v1/bilans/periods/{pLockedId}/lock", null)).StatusCode);

        var delLockedResp = await adminClient.DeleteAsync($"/api/v1/bilans/periods/{pLockedId}");
        Assert.Equal(HttpStatusCode.PreconditionFailed, delLockedResp.StatusCode);

        // 3. Otvoren period sa podacima -> bez force vraća 409 Conflict, bez razloga 400, sa force+razlog 200 OK
        var pDataResp = await adminClient.PostAsJsonAsync("/api/v1/bilans/periods", new { tenantId, year = 2027, month = 3 });
        var pDataId = (await pDataResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var tbResp = await adminClient.PostAsJsonAsync("/api/v1/bilans/trial-balance/rows", new
        {
            tenantId,
            fiscalPeriodId = pDataId,
            fileName = "tb_del.json",
            importMode = "Cumulative",
            rows = new[]
            {
                new { accountCode = "2000", accountName = "Blagajna", openDebit = 0m, openCredit = 0m, periodDebit = 500m, periodCredit = 0m, closeDebit = 500m, closeCredit = 0m },
                new { accountCode = "3000", accountName = "Kapital", openDebit = 0m, openCredit = 0m, periodDebit = 0m, periodCredit = 500m, closeDebit = 0m, closeCredit = 500m }
            }
        });
        Assert.Equal(HttpStatusCode.Created, tbResp.StatusCode);

        var delWithoutForce = await adminClient.DeleteAsync($"/api/v1/bilans/periods/{pDataId}");
        Assert.Equal(HttpStatusCode.Conflict, delWithoutForce.StatusCode);

        var delWithoutReason = await adminClient.DeleteAsync($"/api/v1/bilans/periods/{pDataId}?force=true");
        Assert.Equal(HttpStatusCode.BadRequest, delWithoutReason.StatusCode);

        var delForce = await adminClient.DeleteAsync($"/api/v1/bilans/periods/{pDataId}?force=true&reason=Pogresno+otvoren+period");
        Assert.Equal(HttpStatusCode.OK, delForce.StatusCode);
        var delForceJson = await delForce.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, delForceJson.GetProperty("deletedTrialBalanceImports").GetInt32());

        // 4. Provjera da /mcp izlaže alat obrisi_period
        var mcpTokenResp = await adminClient.PostAsJsonAsync("/api/v1/mcp/tokens", new { name = "Token DeletePeriod Test" });
        var plainToken = (await mcpTokenResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("plaintextToken").GetString()!;
        var mcpList = await SendMcpListToolsAsync(adminClient, plainToken);
        Assert.Equal(HttpStatusCode.OK, mcpList.StatusCode);
        var body = await mcpList.Content.ReadAsStringAsync();
        Assert.Contains("obrisi_period", body);
    }

    [Fact]
    public async Task BulkPeriodDelete_DraftSnapshotDelete_AndStatementAccountingControls_WorkEndToEnd()
    {
        var adminPassword = await EnsureAdminPasswordReadyAsync();
        using var adminClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true
        });

        var loginResp = await adminClient.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = "admin@biztools.ba",
            password = adminPassword,
            rememberMe = false
        });
        Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);

        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        // Namjerno koristimo testni JIB "1234567890123" da provjerimo INVALID_JIB kontrolu
        var tResp = await adminClient.PostAsJsonAsync("/api/v1/tenants", new
        {
            code = $"CTL{suffix}",
            name = $"Kontrola Firma {suffix} d.o.o.",
            taxIdJib = "1234567890123",
            jurisdiction = "BrckoDistrikt",
            sizeCategory = "Small",
            isVatPayer = true,
            currency = "BAM"
        });
        Assert.Equal(HttpStatusCode.Created, tResp.StatusCode);
        var tenantId = (await tResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        // 1. Masovno brisanje fiskalnih perioda (otvoreni prazni + zaključani preskočeni + period sa podacima)
        var p1Id = (await (await adminClient.PostAsJsonAsync("/api/v1/bilans/periods", new { tenantId, year = 2026, month = 1 })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var p2Id = (await (await adminClient.PostAsJsonAsync("/api/v1/bilans/periods", new { tenantId, year = 2026, month = 2 })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var pLockedId = (await (await adminClient.PostAsJsonAsync("/api/v1/bilans/periods", new { tenantId, year = 2026, month = 3 })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsync($"/api/v1/bilans/periods/{pLockedId}/lock", null)).StatusCode);

        var bulkDelEmpty = await adminClient.PostAsJsonAsync("/api/v1/bilans/periods/bulk-delete", new
        {
            tenantId,
            periodIds = new[] { p1Id, p2Id, pLockedId },
            force = false
        });
        Assert.Equal(HttpStatusCode.OK, bulkDelEmpty.StatusCode);
        var bulkDelJson = await bulkDelEmpty.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, bulkDelJson.GetProperty("deletedCount").GetInt32());
        Assert.Equal(1, bulkDelJson.GetProperty("skippedLockedCount").GetInt32());

        // 2. Period za Bilans stanja sa negativnom gotovinom (overdraft), kapitalom 0 i početnim stanjem
        var pAnnualId = (await (await adminClient.PostAsJsonAsync("/api/v1/bilans/periods", new { tenantId, year = 2026, month = 0 })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var pEmptyCompareId = (await (await adminClient.PostAsJsonAsync("/api/v1/bilans/periods", new { tenantId, year = 2025, month = 0 })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var tbResp = await adminClient.PostAsJsonAsync("/api/v1/bilans/trial-balance/rows", new
        {
            tenantId,
            fiscalPeriodId = pAnnualId,
            fileName = "tb_overdraft.json",
            importMode = "Cumulative",
            rows = new[]
            {
                // Početno stanje: Kupci 10000 / Dobavljači 10000 (uravnoteženo); Zaključno: Kupci 12000, Gotovina -2000 (overdraft), Dobavljači 10000
                new { accountCode = "2110", accountName = "Kupci u zemlji", openDebit = 10000m, openCredit = 0m, periodDebit = 2000m, periodCredit = 0m, closeDebit = 12000m, closeCredit = 0m },
                new { accountCode = "2000", accountName = "Transakcijski račun - minus", openDebit = 0m, openCredit = 0m, periodDebit = 0m, periodCredit = 2000m, closeDebit = 0m, closeCredit = 2000m },
                new { accountCode = "4320", accountName = "Dobavljači u zemlji", openDebit = 0m, openCredit = 10000m, periodDebit = 0m, periodCredit = 0m, closeDebit = 0m, closeCredit = 10000m }
            }
        });
        Assert.Equal(HttpStatusCode.Created, tbResp.StatusCode);

        // 2a. Izabran prazan uporedni period -> comparePeriodLabel mora biti null + upozorenje COMPARE_PERIOD_NO_DATA
        var stEmptyCmp = await (await adminClient.GetAsync($"/api/v1/bilans/reports/statement?tenantId={tenantId}&fiscalPeriodId={pAnnualId}&statementType=BalanceSheet&compareFiscalPeriodId={pEmptyCompareId}"))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Null, stEmptyCmp.GetProperty("comparePeriodLabel").ValueKind);
        var warnCodesEmptyCmp = stEmptyCmp.GetProperty("validationWarnings").EnumerateArray().Select(w => w.GetProperty("code").GetString()).ToList();
        Assert.Contains("COMPARE_PERIOD_NO_DATA", warnCodesEmptyCmp);
        Assert.Contains("NEGATIVE_CASH_OVERDRAFT", warnCodesEmptyCmp);
        Assert.Contains("ZERO_SHARE_CAPITAL", warnCodesEmptyCmp);
        Assert.Contains("INVALID_JIB", warnCodesEmptyCmp);

        // 2b. Bez izabranog uporednog perioda -> automatski koristi Početno stanje + overdraft reklasifikacija čuva ravnotežu
        var stReclass = await (await adminClient.GetAsync($"/api/v1/bilans/reports/statement?tenantId={tenantId}&fiscalPeriodId={pAnnualId}&statementType=BalanceSheet&reclassifyOverdraft=true"))
            .Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Početno stanje", stReclass.GetProperty("comparePeriodLabel").GetString());
        Assert.True(stReclass.GetProperty("isStatementBalanced").GetBoolean());
        Assert.Equal(12000m, stReclass.GetProperty("totalAssets").GetDecimal());
        Assert.Equal(12000m, stReclass.GetProperty("totalLiabilitiesAndEquity").GetDecimal());
        var cashLine = stReclass.GetProperty("lines").EnumerateArray().First(l => l.GetProperty("aopCode").GetString() == "010");
        var liabLine = stReclass.GetProperty("lines").EnumerateArray().First(l => l.GetProperty("aopCode").GetString() == "111");
        Assert.Equal(0m, cashLine.GetProperty("currentAmount").GetDecimal());
        Assert.Equal(2000m, liabLine.GetProperty("currentAmount").GetDecimal());
        var warnCodesReclass = stReclass.GetProperty("validationWarnings").EnumerateArray().Select(w => w.GetProperty("code").GetString()).ToList();
        Assert.Contains("OVERDRAFT_RECLASSIFIED", warnCodesReclass);
        Assert.Contains("COMPARE_FROM_OPENING_BALANCE", warnCodesReclass);

        // 3. Snimanje nacrta, izvoz PDF/XLSX, brisanje nacrta, te blokada brisanja finalizovanog izvještaja
        var draft1Resp = await adminClient.PostAsJsonAsync("/api/v1/bilans/reports/snapshots", new
        {
            tenantId,
            fiscalPeriodId = pAnnualId,
            statementType = "BalanceSheet",
            reclassifyNegativeCashOverdraft = true
        });
        Assert.Equal(HttpStatusCode.Created, draft1Resp.StatusCode);
        var draft1Id = (await draft1Resp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var pdfResp = await adminClient.GetAsync($"/api/v1/bilans/reports/snapshots/{draft1Id}/export/pdf");
        Assert.Equal(HttpStatusCode.OK, pdfResp.StatusCode);
        Assert.True((await pdfResp.Content.ReadAsByteArrayAsync()).Length > 500);

        var xlsxResp = await adminClient.GetAsync($"/api/v1/bilans/reports/snapshots/{draft1Id}/export/xlsx");
        Assert.Equal(HttpStatusCode.OK, xlsxResp.StatusCode);
        Assert.True((await xlsxResp.Content.ReadAsByteArrayAsync()).Length > 500);

        var delDraftResp = await adminClient.DeleteAsync($"/api/v1/bilans/reports/snapshots/{draft1Id}");
        Assert.Equal(HttpStatusCode.OK, delDraftResp.StatusCode);

        // Finalizovani izvještaj se NE smije obrisati (412 PreconditionFailed)
        var draft2Resp = await adminClient.PostAsJsonAsync("/api/v1/bilans/reports/snapshots", new
        {
            tenantId,
            fiscalPeriodId = pAnnualId,
            statementType = "BalanceSheet"
        });
        var draft2Id = (await draft2Resp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await adminClient.PostAsync($"/api/v1/bilans/reports/snapshots/{draft2Id}/finalize", null)).StatusCode);

        var delFinalizedResp = await adminClient.DeleteAsync($"/api/v1/bilans/reports/snapshots/{draft2Id}");
        Assert.Equal(HttpStatusCode.PreconditionFailed, delFinalizedResp.StatusCode);

        // 4. Provjera MCP pariteta za nove alate
        var mcpTokenResp = await adminClient.PostAsJsonAsync("/api/v1/mcp/tokens", new { name = "Token BulkAndDraft Test" });
        var plainToken = (await mcpTokenResp.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("plaintextToken").GetString()!;
        var mcpList = await SendMcpListToolsAsync(adminClient, plainToken);
        var mcpBody = await mcpList.Content.ReadAsStringAsync();
        Assert.Contains("obrisi_periode_masovno", mcpBody);
        Assert.Contains("obrisi_nacrt_izvjestaja", mcpBody);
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
